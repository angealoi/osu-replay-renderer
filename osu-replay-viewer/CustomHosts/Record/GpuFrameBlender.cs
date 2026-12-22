using osuTK.Graphics.ES30;
using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace osu_replay_renderer_netcore.CustomHosts.Record
{
    /// <summary>
    /// Turns the frames the game draws into the frames of the video, on the graphics card.
    ///
    /// Motion blur draws many frames for each one of the video. Taking every one of them off
    /// the graphics card and handing it to FFmpeg to blend is what made that slow: at 1080p a
    /// frame is 8 MB, and there are hundreds of them for a second of video. Here they are
    /// blended where they were drawn, and only the finished frame is taken off.
    ///
    /// Each drawn frame is copied into a texture and added, with its weight, to the sums of
    /// the video frames it belongs to. Where more frames are blended than are drawn per video
    /// frame, one drawn frame belongs to more than one of them, so there are several sums.
    /// When a video frame's last drawn frame has been added, its sum is divided out into an
    /// ordinary picture, turned the right way up, and read back through a buffer the graphics
    /// card fills in its own time; it is collected one frame later and written by a thread of
    /// its own, so the game never waits for the transfer or for FFmpeg.
    ///
    /// The game's renderer keeps track of the state it has set, so everything changed here is
    /// put back as it was found.
    /// </summary>
    public sealed class GpuFrameBlender : IDisposable
    {
        private readonly int width, height;
        private readonly int step, window;
        private readonly float[] weights;

        private readonly int program, vertexArray;
        private readonly int weightUniform, flipUniform;

        private readonly int copyFramebuffer, copyTexture;
        private readonly int[] sumFramebuffers, sumTextures;
        private readonly double[] sums;
        private readonly int resultFramebuffer, resultTexture;

        private readonly int[] packBuffers = new int[2];
        private long resultsRead;

        private long drawn;
        private int discard;
        private readonly bool planar;
        private readonly bool direct;
        private readonly int frameSize;
        private readonly int partUniform, brightFramebuffer, tintFramebuffer;

        private readonly BlockingCollection<byte[]> toWrite = new BlockingCollection<byte[]>(4);
        private readonly ConcurrentBag<byte[]> spare = new ConcurrentBag<byte[]>();
        private readonly Thread writer;
        private Exception writeFailure;

        /// <summary>How far out on the bell curve the first and last blended frames sit; danser's value.</summary>
        private const double bell_width = 1.5;

        /// <param name="step">Frames drawn for each frame of the video.</param>
        /// <param name="window">Frames blended into each frame of the video.</param>
        /// <param name="write">Takes a finished frame: rows from the top, four bytes a pixel.</param>
        /// <param name="discard">How many of the first frames to throw away instead of handing them over.</param>
        /// <param name="planar">Whether to hand frames over as brightness and colour apart (NV12) instead of red, green, blue and alpha.</param>
        public GpuFrameBlender(int width, int height, int step, int window, Action<byte[]> write, int discard = 0, bool planar = false)
        {
            this.discard = discard;
            this.planar = planar;
            frameSize = planar ? width * height * 3 / 2 : width * height * 4;

            // With one drawn frame to each frame of the video there is nothing to blend:
            // the frame goes from where it was drawn to its final form without the sums.
            direct = Math.Max(step, 1) == 1 && Math.Max(window, 1) == 1 && discard == 0;
            this.width = width;
            this.height = height;
            this.step = Math.Max(step, 1);
            this.window = Math.Max(window, 1);

            // Most in the middle and less towards both ends, so that the blur fades out.
            weights = new float[this.window];

            for (int i = 0; i < this.window; i++)
            {
                double x = this.window == 1 ? 0 : (i - (this.window - 1) / 2.0) / ((this.window - 1) / 2.0) * bell_width;
                weights[i] = (float)Math.Exp(-x * x / 2);
            }

            // Whatever went wrong before this is not this class's doing.
            while (GL.GetError() != ErrorCode.NoError)
            {
            }

            var saved = new State();
            check("reading the state");

            try
            {
                bool embedded = GL.GetString(StringName.Version).Contains("OpenGL ES");
                string version = embedded ? "#version 300 es\nprecision highp float;\n" : "#version 330 core\n";

                program = link(
                    version + @"
out vec2 at;
void main()
{
    vec2 corner = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
    at = corner;
    gl_Position = vec4(corner * 2.0 - 1.0, 0.0, 1.0);
}",
                    version + @"
uniform sampler2D picture;
uniform float weight;
uniform float flip;
uniform int part;
in vec2 at;
out vec4 colour;
void main()
{
    vec4 c = texture(picture, vec2(at.x, mix(at.y, 1.0 - at.y, flip))) * weight;

    // Brightness, and colour as two differences from it, by the rule for high definition video.
    if (part == 1)
        colour = vec4(dot(c.rgb, vec3(0.1826, 0.6142, 0.0620)) + 0.0627, 0.0, 0.0, 1.0);
    else if (part == 2)
        colour = vec4(dot(c.rgb, vec3(-0.1006, -0.3386, 0.4392)) + 0.5020, dot(c.rgb, vec3(0.4392, -0.3989, -0.0403)) + 0.5020, 0.0, 1.0);
    else
        colour = c;
}");

                partUniform = GL.GetUniformLocation(program, "part");

                weightUniform = GL.GetUniformLocation(program, "weight");
                flipUniform = GL.GetUniformLocation(program, "flip");

                GL.UseProgram(program);
                GL.Uniform1(GL.GetUniformLocation(program, "picture"), 0);

                check("the shaders");
                vertexArray = GL.GenVertexArray();

                GL.ActiveTexture(TextureUnit.Texture0);

                (copyFramebuffer, copyTexture) = target(false);

                if (planar && direct)
                {
                    // Colour values are read straight from the copy, between its pixels.
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)All.Linear);
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)All.Linear);
                }
                (resultFramebuffer, resultTexture) = target(false);

                if (planar)
                {
                    // Read between its pixels, the finished picture gives the mean of four for each colour value.
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)All.Linear);
                    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)All.Linear);

                    (brightFramebuffer, _) = target(false, width, height, 0x8229 /* R8 */, 0x1903 /* red */);
                    (tintFramebuffer, _) = target(false, width / 2, height / 2, 0x822B /* RG8 */, 0x8227 /* red and green */);
                }
                check("the picture textures");

                int count = (this.window + this.step - 1) / this.step;

                sumFramebuffers = new int[count];
                sumTextures = new int[count];
                sums = new double[count];

                for (int i = 0; i < count; i++)
                    (sumFramebuffers[i], sumTextures[i]) = target(true);

                check("the sum textures");

                for (int i = 0; i < packBuffers.Length; i++)
                {
                    packBuffers[i] = GL.GenBuffer();
                    GL.BindBuffer(BufferTarget.PixelPackBuffer, packBuffers[i]);
                    GL.BufferData(BufferTarget.PixelPackBuffer, (IntPtr)frameSize, IntPtr.Zero, BufferUsageHint.StreamRead);
                }

                check("the read-back buffers");
            }
            finally
            {
                saved.Restore();
            }

            writer = new Thread(() =>
            {
                try
                {
                    foreach (byte[] frame in toWrite.GetConsumingEnumerable())
                    {
                        write(frame);
                        spare.Add(frame);
                    }
                }
                catch (Exception e)
                {
                    writeFailure = e;

                    // Nothing is taking frames any more; do not let the game wait for room.
                    while (toWrite.TryTake(out _, 100))
                    {
                    }
                }
            })
            {
                IsBackground = true,
                Name = "Video frame writer",
            };

            writer.Start();
        }

        private static void check(string what)
        {
            ErrorCode error = GL.GetError();
            if (error != ErrorCode.NoError) throw new InvalidOperationException($"the graphics card refused {what}: {error}");
        }

        /// <summary>A texture to draw into, and the framebuffer that draws into it.</summary>
        private (int framebuffer, int texture) target(bool sum) => target(sum, width, height, 0, 0);

        private (int framebuffer, int texture) target(bool sum, int width, int height, int kind, int layout)
        {
            int texture = GL.GenTexture();

            GL.BindTexture(TextureTarget.Texture2D, texture);

            // Sums hold more than a picture's range, and finer steps.
            if (sum)
                GL.TexImage2D(TextureTarget2d.Texture2D, 0, (TextureComponentCount)0x881A /* RGBA16F */, width, height, 0, PixelFormat.Rgba, (PixelType)0x140B /* half float */, IntPtr.Zero);
            else if (kind != 0)
                GL.TexImage2D(TextureTarget2d.Texture2D, 0, (TextureComponentCount)kind, width, height, 0, (PixelFormat)layout, PixelType.UnsignedByte, IntPtr.Zero);
            else
                GL.TexImage2D(TextureTarget2d.Texture2D, 0, TextureComponentCount.Rgba8, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);

            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)All.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)All.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)All.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)All.ClampToEdge);

            int framebuffer = GL.GenFramebuffer();

            GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget2d.Texture2D, texture, 0);

            FramebufferErrorCode status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != FramebufferErrorCode.FramebufferComplete) throw new InvalidOperationException("the graphics card cannot draw into such a texture: " + status);

            return (framebuffer, texture);
        }

        private static int link(string vertexSource, string fragmentSource)
        {
            int compile(ShaderType type, string source)
            {
                int shader = GL.CreateShader(type);

                GL.ShaderSource(shader, source);
                GL.CompileShader(shader);
                GL.GetShader(shader, ShaderParameter.CompileStatus, out int compiled);

                if (compiled == 0) throw new InvalidOperationException("a shader did not compile: " + GL.GetShaderInfoLog(shader));

                return shader;
            }

            int vertex = compile(ShaderType.VertexShader, vertexSource);
            int fragment = compile(ShaderType.FragmentShader, fragmentSource);
            int program = GL.CreateProgram();

            GL.AttachShader(program, vertex);
            GL.AttachShader(program, fragment);
            GL.LinkProgram(program);
            GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int linked);

            if (linked == 0) throw new InvalidOperationException("the shaders did not link: " + GL.GetProgramInfoLog(program));

            GL.DeleteShader(vertex);
            GL.DeleteShader(fragment);

            return program;
        }

        /// <summary>
        /// Take in the frame the game has just drawn. To be called with the game's graphics
        /// context current and the frame still in the framebuffer it was drawn to.
        /// </summary>
        public void Add()
        {
            if (writeFailure != null) throw new InvalidOperationException("Frames can no longer be written: " + writeFailure.Message, writeFailure);

            var saved = new State();

            try
            {
                GL.Disable(EnableCap.ScissorTest);
                GL.Disable(EnableCap.DepthTest);
                GL.Disable(EnableCap.StencilTest);
                GL.ColorMask(true, true, true, true);
                GL.PixelStore(PixelStoreParameter.PackAlignment, 1);

                // The drawn frame cannot be read as a texture where it is.
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, saved.DrawFramebuffer);
                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, copyFramebuffer);
                GL.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);

                GL.UseProgram(program);
                GL.BindVertexArray(vertexArray);
                GL.Viewport(0, 0, width, height);
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BlendEquation(BlendEquationMode.FuncAdd);
                GL.BlendFunc(BlendingFactorSrc.One, BlendingFactorDest.One);

                if (direct)
                {
                    GL.Disable(EnableCap.Blend);

                    collect();

                    GL.BindBuffer(BufferTarget.PixelPackBuffer, packBuffers[resultsRead % 2]);
                    GL.BindTexture(TextureTarget.Texture2D, copyTexture);
                    GL.Uniform1(weightUniform, 1f);
                    GL.Uniform1(flipUniform, 1f);

                    if (planar)
                    {
                        GL.BindFramebuffer(FramebufferTarget.Framebuffer, brightFramebuffer);
                        GL.Uniform1(partUniform, 1);
                        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
                        GL.ReadPixels(0, 0, width, height, (PixelFormat)0x1903, PixelType.UnsignedByte, IntPtr.Zero);

                        GL.BindFramebuffer(FramebufferTarget.Framebuffer, tintFramebuffer);
                        GL.Viewport(0, 0, width / 2, height / 2);
                        GL.Uniform1(partUniform, 2);
                        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
                        GL.ReadPixels(0, 0, width / 2, height / 2, (PixelFormat)0x8227, PixelType.UnsignedByte, (IntPtr)(width * height));

                        GL.Uniform1(partUniform, 0);
                    }
                    else
                    {
                        GL.BindFramebuffer(FramebufferTarget.Framebuffer, resultFramebuffer);
                        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
                        GL.ReadPixels(0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
                    }

                    resultsRead++;
                    drawn++;
                    return;
                }

                // The video frames whose blended stretch this drawn frame falls in. Frame j ends
                // with drawn frame (j + 1) * step - 1 and reaches back `window` frames from there.
                long first = drawn / step;
                long last = (drawn + window) / step - 1;

                for (long j = first; j <= last; j++)
                {
                    int sum = (int)(j % sums.Length);
                    long end = (j + 1) * step - 1;
                    float weight = weights[(int)(drawn - (end - window + 1))];

                    // Its first frame replaces what the sum held; the rest are added to it.
                    if (sums[sum] == 0)
                        GL.Disable(EnableCap.Blend);
                    else
                        GL.Enable(EnableCap.Blend);

                    GL.BindFramebuffer(FramebufferTarget.Framebuffer, sumFramebuffers[sum]);
                    GL.BindTexture(TextureTarget.Texture2D, copyTexture);
                    GL.Uniform1(weightUniform, weight);
                    GL.Uniform1(flipUniform, 0f);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

                    sums[sum] += weight;

                    if (drawn != end) continue;

                    if (discard > 0)
                    {
                        discard--;
                        sums[sum] = 0;
                        continue;
                    }

                    // Complete: divided out, turned the right way up, and sent on its way.
                    GL.Disable(EnableCap.Blend);
                    GL.BindFramebuffer(FramebufferTarget.Framebuffer, resultFramebuffer);
                    GL.BindTexture(TextureTarget.Texture2D, sumTextures[sum]);
                    GL.Uniform1(weightUniform, (float)(1 / sums[sum]));
                    GL.Uniform1(flipUniform, 1f);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

                    sums[sum] = 0;

                    collect();

                    GL.BindBuffer(BufferTarget.PixelPackBuffer, packBuffers[resultsRead % 2]);

                    if (planar)
                    {
                        // Brightness for every pixel, then the two colour values for every four, one after the other.
                        GL.BindTexture(TextureTarget.Texture2D, resultTexture);
                        GL.Uniform1(weightUniform, 1f);
                        GL.Uniform1(flipUniform, 0f);

                        GL.BindFramebuffer(FramebufferTarget.Framebuffer, brightFramebuffer);
                        GL.Uniform1(partUniform, 1);
                        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
                        GL.ReadPixels(0, 0, width, height, (PixelFormat)0x1903, PixelType.UnsignedByte, IntPtr.Zero);

                        GL.BindFramebuffer(FramebufferTarget.Framebuffer, tintFramebuffer);
                        GL.Viewport(0, 0, width / 2, height / 2);
                        GL.Uniform1(partUniform, 2);
                        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
                        GL.ReadPixels(0, 0, width / 2, height / 2, (PixelFormat)0x8227, PixelType.UnsignedByte, (IntPtr)(width * height));

                        GL.Viewport(0, 0, width, height);
                        GL.Uniform1(partUniform, 0);
                    }
                    else
                        GL.ReadPixels(0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);

                    resultsRead++;
                }

                drawn++;
            }
            finally
            {
                saved.Restore();
            }
        }

        /// <summary>Take the frame read back last out of its buffer, the graphics card having had a frame's time to fill it.</summary>
        private void collect()
        {
            if (resultsRead == 0) return;

            int size = frameSize;

            if (!spare.TryTake(out byte[] frame)) frame = new byte[size];

            GL.BindBuffer(BufferTarget.PixelPackBuffer, packBuffers[(resultsRead - 1) % 2]);

            IntPtr mapped = GL.MapBufferRange(BufferTarget.PixelPackBuffer, IntPtr.Zero, (IntPtr)size, BufferAccessMask.MapReadBit);
            if (mapped == IntPtr.Zero) throw new InvalidOperationException("a frame could not be read back from the graphics card: " + GL.GetError());

            Marshal.Copy(mapped, frame, 0, size);
            GL.UnmapBuffer(BufferTarget.PixelPackBuffer);

            toWrite.Add(frame);
        }

        /// <summary>
        /// Send on the last frame, which is still on the graphics card, and wait until every
        /// frame has been written. To be called with the game's graphics context current.
        /// </summary>
        public void Finish()
        {
            if (toWrite.IsAddingCompleted) return;

            if (writeFailure == null)
            {
                var saved = new State();

                try
                {
                    collect();
                }
                finally
                {
                    saved.Restore();
                }
            }

            toWrite.CompleteAdding();
            writer.Join();

            if (writeFailure != null) throw new InvalidOperationException("Frames could not be written: " + writeFailure.Message, writeFailure);
        }

        public void Dispose()
        {
            if (!toWrite.IsAddingCompleted)
            {
                toWrite.CompleteAdding();
                writer.Join(2000);
            }
        }

        /// <summary>What of the graphics state is changed here, as it was found.</summary>
        private readonly struct State
        {
            public readonly int DrawFramebuffer;

            private readonly int readFramebuffer, program, vertexArray, activeTexture, texture, packBuffer, packAlignment;
            private readonly int blendSourceColour, blendDestinationColour, blendSourceAlpha, blendDestinationAlpha, blendEquationColour, blendEquationAlpha;
            private readonly bool blend, scissor, depth, stencil;
            private readonly int[] viewport;
            private readonly bool[] colourMask;

            public State()
            {
                DrawFramebuffer = GL.GetInteger((GetPName)0x8CA6);
                readFramebuffer = GL.GetInteger((GetPName)0x8CAA);
                program = GL.GetInteger(GetPName.CurrentProgram);
                vertexArray = GL.GetInteger((GetPName)0x85B5);
                activeTexture = GL.GetInteger(GetPName.ActiveTexture);

                GL.ActiveTexture(TextureUnit.Texture0);
                texture = GL.GetInteger(GetPName.TextureBinding2D);

                packBuffer = GL.GetInteger((GetPName)0x88ED);
                packAlignment = GL.GetInteger(GetPName.PackAlignment);

                blend = GL.IsEnabled(EnableCap.Blend);
                scissor = GL.IsEnabled(EnableCap.ScissorTest);
                depth = GL.IsEnabled(EnableCap.DepthTest);
                stencil = GL.IsEnabled(EnableCap.StencilTest);

                blendSourceColour = GL.GetInteger(GetPName.BlendSrcRgb);
                blendDestinationColour = GL.GetInteger(GetPName.BlendDstRgb);
                blendSourceAlpha = GL.GetInteger(GetPName.BlendSrcAlpha);
                blendDestinationAlpha = GL.GetInteger(GetPName.BlendDstAlpha);
                blendEquationColour = GL.GetInteger(GetPName.BlendEquationRgb);
                blendEquationAlpha = GL.GetInteger(GetPName.BlendEquationAlpha);

                viewport = new int[4];
                GL.GetInteger(GetPName.Viewport, viewport);

                colourMask = new bool[4];
                GL.GetBoolean(GetPName.ColorWritemask, colourMask);
            }

            public void Restore()
            {
                static void set(EnableCap what, bool on)
                {
                    if (on)
                        GL.Enable(what);
                    else
                        GL.Disable(what);
                }

                GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, DrawFramebuffer);
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, readFramebuffer);
                GL.UseProgram(program);
                GL.BindVertexArray(vertexArray);
                GL.BindBuffer(BufferTarget.PixelPackBuffer, packBuffer);
                GL.PixelStore(PixelStoreParameter.PackAlignment, packAlignment);

                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, texture);
                GL.ActiveTexture((TextureUnit)activeTexture);

                set(EnableCap.Blend, blend);
                set(EnableCap.ScissorTest, scissor);
                set(EnableCap.DepthTest, depth);
                set(EnableCap.StencilTest, stencil);

                GL.BlendEquationSeparate((BlendEquationMode)blendEquationColour, (BlendEquationMode)blendEquationAlpha);
                GL.BlendFuncSeparate((BlendingFactorSrc)blendSourceColour, (BlendingFactorDest)blendDestinationColour, (BlendingFactorSrc)blendSourceAlpha, (BlendingFactorDest)blendDestinationAlpha);

                GL.Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
                GL.ColorMask(colourMask[0], colourMask[1], colourMask[2], colourMask[3]);
            }
        }
    }
}
