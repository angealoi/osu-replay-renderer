using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Platform;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// Lets the HUD pieces be moved about while the replay plays, the way an in-game overlay
    /// editor does: what is moved is the real piece over the real game, so what is seen here
    /// is what a render shows.
    ///
    ///   click                 select a piece; Ctrl+click adds it to, or takes it out of, a group
    ///   drag                  move the selection; with Shift, along one axis only
    ///   arrows                move by 1 pixel; with Shift, by 10
    ///   wheel, + and -        size; + and - by 1%, with Shift by 10%
    ///   C                     put the selection on the middle of the screen; with Shift, up and down
    ///   S                     snapping to the screen's and the other pieces' edges and centres
    ///   Tab                   select the next piece; with Shift, the one before
    ///   Delete                put the selection back where it usually stands; with Shift, everything
    ///   Backspace             undo; with Shift, everything since the editor opened
    ///   Escape                close the editor
    ///
    /// A pixel here is one of a 1920 x 1080 video's. Every change is saved as it is made.
    /// </summary>
    public partial class HudLayoutEditor : CompositeDrawable
    {
        public class Piece
        {
            public string Name;
            public string Label;
            public Drawable Drawable;
            public Vector2 DefaultPosition;

            /// <summary>
            /// A piece sized in tenths of a percent, about its middle, and which lies under the
            /// others: the field the notes are on.
            /// </summary>
            public bool Fine;

            internal Container Frame;
            internal Box Fill;
            internal OsuSpriteText Caption;
        }

        private static readonly Color4 selected_colour = new Color4(255, 255, 0, 255);
        private static readonly Color4 hover_colour = Color4.White;
        private static readonly Color4 idle_colour = new Color4(150, 150, 150, 255);
        private static readonly Color4 snap_colour = new Color4(255, 255, 255, 150);
        private static readonly Color4 centre_colour = new Color4(255, 80, 160, 255);
        private static readonly Color4 lock_colour = new Color4(0, 255, 255, 170);

        /// <summary>The size of the screen that positions are counted in.</summary>
        private static readonly Vector2 pixels = new Vector2(1920, 1080);

        /// <summary>How far the pointer travels, in pixels, before a press counts as a drag.</summary>
        private const float click_tolerance = 3;

        /// <summary>How near, in pixels, an edge has to come to another to be pulled onto it.</summary>
        private const float snap_distance = 8;

        /// <summary>The middle of the screen pulls from further away, and wins over anything nearer.</summary>
        private const float centre_snap_distance = 16;

        private const int undo_limit = 64;

        private const float min_scale = 0.3f;
        private const float max_scale = 3f;

        private readonly List<Piece> pieces;
        private readonly HashSet<Piece> selection = new HashSet<Piece>();
        private Piece hovered;

        // A drag in progress. Positions are in pixels throughout.
        private Piece dragged;
        private bool dragMoved;
        private Vector2 dragStartMouse;
        private Dictionary<Piece, Vector2> dragStartPositions;

        // While Shift is held during a drag, the drag keeps to one axis.
        private bool axisLocked;
        private bool? lockedToX;
        private Vector2 lockMouse;
        private Dictionary<Piece, Vector2> lockPositions;

        private bool snapping = true;
        private float? snapLineX;
        private float? snapLineY;

        private readonly List<Dictionary<Piece, (Vector2 position, float scale)>> undo = new List<Dictionary<Piece, (Vector2, float)>>();
        private Dictionary<Piece, (Vector2 position, float scale)> atStart;

        // Held keys repeat on a real clock: the game's own stops when the replay does.
        private readonly Stopwatch repeatClock = Stopwatch.StartNew();
        private readonly HashSet<Key> heldKeys = new HashSet<Key>();
        private bool shiftHeld;
        private double nextRepeat;

        private Box guideX, guideY, lockGuide, centreX, centreY;
        private OsuSpriteText info;

        [Resolved]
        private GameHost host { get; set; }

        public HudLayoutEditor(IEnumerable<Piece> pieces)
        {
            this.pieces = pieces.ToList();
            RelativeSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            foreach (var piece in pieces)
            {
                AddInternal(piece.Frame = new Container
                {
                    Masking = true,
                    BorderThickness = 2,
                    CornerRadius = 3,
                    Child = piece.Fill = new Box { RelativeSizeAxes = Axes.Both, Alpha = 0.08f },
                });

                AddInternal(piece.Caption = new OsuSpriteText
                {
                    Origin = Anchor.BottomLeft,
                    Font = OsuFont.Default.With(size: 13, weight: FontWeight.Bold),
                    Shadow = true,
                });
            }

            AddRangeInternal(new Drawable[]
            {
                // The middle of the screen, always shown while snapping is on.
                centreX = new Box { RelativeSizeAxes = Axes.Y, Width = 1, Anchor = Anchor.TopCentre, Origin = Anchor.TopCentre, Colour = centre_colour },
                centreY = new Box { RelativeSizeAxes = Axes.X, Height = 1, Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, Colour = centre_colour },
                guideX = new Box { RelativeSizeAxes = Axes.Y, Width = 1, Origin = Anchor.TopCentre, Colour = snap_colour, Alpha = 0 },
                guideY = new Box { RelativeSizeAxes = Axes.X, Height = 1, Origin = Anchor.CentreLeft, Colour = snap_colour, Alpha = 0 },
                lockGuide = new Box { Colour = lock_colour, Alpha = 0 },
                // In the middle of the screen, where only the field is, and that is far larger.
                new Container
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    AutoSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 6,
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black, Alpha = 0.8f },
                        new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Vertical,
                            Spacing = new Vector2(0, 2),
                            Margin = new MarginPadding { Horizontal = 14, Vertical = 7 },
                            Children = new Drawable[]
                            {
                                helpLine("끌기: 이동  ·  Shift+끌기: 축 고정  ·  방향키: 1px (Shift 10px)  ·  휠, + −: 크기 (Shift 10배)"),
                                helpLine("C: 화면 가로 정중앙 (Shift 세로)  ·  S: 스냅  ·  Tab: 다음 조각  ·  Ctrl+클릭: 묶기  ·  Del: 기본 위치 (Shift 전부)  ·  Backspace: 되돌리기 (Shift 전부)  ·  Esc: 닫기"),
                                info = new OsuSpriteText
                                {
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Margin = new MarginPadding { Top = 3 },
                                    Font = OsuFont.Default.With(size: 14, weight: FontWeight.Bold),
                                    Colour = selected_colour,
                                },
                            },
                        },
                    },
                },
            });

            atStart = capture();

            if (pieces.Count > 0) selection.Add(pieces[0]);
        }

        private static OsuSpriteText helpLine(string text) => new OsuSpriteText
        {
            Anchor = Anchor.TopCentre,
            Origin = Anchor.TopCentre,
            Font = OsuFont.Default.With(size: 12.5f, weight: FontWeight.SemiBold),
            Text = text,
        };

        // The whole screen is the editor's: nothing under it should react to the mouse.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => true;

        #region Places, in pixels

        private static Vector2 parentSize(Piece piece)
        {
            Vector2 size = piece.Drawable.Parent.ChildSize;
            return new Vector2(Math.Max(size.X, 1), Math.Max(size.Y, 1));
        }

        /// <summary>
        /// How far along its own width the point a piece is placed by lies: 0 for a piece placed
        /// by its left edge, a half for one placed by its middle, which then stays in the middle
        /// whatever its width turns out to be.
        /// </summary>
        private static float originOf(Piece piece) => piece.Drawable.Origin.HasFlag(Anchor.x1) ? 0.5f : 0;

        /// <summary>A piece's bottom-left corner.</summary>
        private static Vector2 positionOf(Piece piece) => piece.Drawable.Position * pixels - new Vector2(originOf(piece) * sizeOf(piece).X, 0);

        private static Vector2 sizeOf(Piece piece) => Vector2.Divide(piece.Drawable.DrawSize * piece.Drawable.Scale, parentSize(piece)) * pixels;

        /// <summary>Put a piece's corner somewhere, held where the whole piece still fits on the screen.</summary>
        private static void moveTo(Piece piece, Vector2 position)
        {
            Vector2 size = sizeOf(piece);

            position.X = Math.Clamp(position.X, 0, Math.Max(pixels.X - size.X, 0));
            position.Y = Math.Clamp(position.Y, Math.Min(size.Y, pixels.Y), pixels.Y);

            piece.Drawable.Position = Vector2.Divide(position + new Vector2(originOf(piece) * size.X, 0), pixels);
        }

        private Vector2 mousePixels(Vector2 screenSpacePosition) => Vector2.Divide(ToLocalSpace(screenSpacePosition), new Vector2(Math.Max(DrawWidth, 1), Math.Max(DrawHeight, 1))) * pixels;

        #endregion

        protected override void Update()
        {
            base.Update();

            // The game hides the pointer during play.
            if (host.Window != null)
                host.Window.CursorState &= ~CursorState.Hidden;

            readKeys();
            repeatHeldKeys();

            foreach (var piece in pieces)
            {
                RectangleF box = ToLocalSpace(piece.Drawable.ScreenSpaceDrawQuad).AABBFloat;
                bool selected = selection.Contains(piece);
                Color4 colour = selected ? selected_colour : piece == hovered ? hover_colour : idle_colour;

                piece.Frame.Position = box.TopLeft - new Vector2(3);
                piece.Frame.Size = box.Size + new Vector2(6);
                piece.Frame.BorderColour = colour;
                piece.Frame.BorderThickness = selected ? 2.5f : 1.5f;
                piece.Fill.Colour = colour;
                piece.Fill.Alpha = selected ? 0.14f : 0.06f;

                piece.Caption.Position = box.TopLeft - new Vector2(3, 5);
                piece.Caption.Colour = colour;
                piece.Caption.Text = $"{piece.Label} {piece.Drawable.Scale.X * 100:0.#}%";
            }

            // Faint until something is held on them.
            centreX.Alpha = !snapping ? 0 : snapLineX == pixels.X / 2 ? 1 : 0.3f;
            centreY.Alpha = !snapping ? 0 : snapLineY == pixels.Y / 2 ? 1 : 0.3f;

            guideX.Alpha = snapLineX != null ? 1 : 0;
            guideY.Alpha = snapLineY != null ? 1 : 0;
            if (snapLineX is float x) guideX.X = x / pixels.X * DrawWidth;
            if (snapLineY is float y) guideY.Y = y / pixels.Y * DrawHeight;

            updateLockGuide();
            updateInfo();
        }

        private void updateLockGuide()
        {
            if (dragged == null || lockedToX == null)
            {
                lockGuide.Alpha = 0;
                return;
            }

            // Through the middle of the piece being dragged, along the way it can still go.
            Vector2 centre = ToLocalSpace(dragged.Drawable.ScreenSpaceDrawQuad).AABBFloat.Centre;

            lockGuide.Alpha = 1;

            if (lockedToX == true)
            {
                lockGuide.Position = new Vector2(0, centre.Y);
                lockGuide.Size = new Vector2(DrawWidth, 1);
            }
            else
            {
                lockGuide.Position = new Vector2(centre.X, 0);
                lockGuide.Size = new Vector2(1, DrawHeight);
            }
        }

        private void updateInfo()
        {
            string state = $"스냅 {(snapping ? "켜짐" : "꺼짐")}";

            if (selection.Count == 0)
                info.Text = $"선택한 조각 없음  ·  {state}";
            else if (selection.Count == 1)
            {
                Piece piece = selection.First();
                Vector2 position = positionOf(piece);
                Vector2 size = sizeOf(piece);

                // Shown as the top-left corner, the way an image editor would.
                info.Text = $"{piece.Label}  ·  X {position.X:0}  Y {position.Y - size.Y:0}  ·  {size.X:0} x {size.Y:0}  ·  {piece.Drawable.Scale.X * 100:0.#}%  ·  {state}";
            }
            else
                info.Text = $"{selection.Count}개 묶음  ·  {state}";
        }

        #region Mouse

        /// <summary>
        /// A selected piece wins where pieces lie over one another; otherwise the smallest, so
        /// that a small piece lying on a large one can still be reached.
        /// </summary>
        private Piece pieceAt(Vector2 screenSpacePosition)
        {
            var under = pieces.Where(p => p.Drawable.ScreenSpaceDrawQuad.AABBFloat.Inflate(4).Contains(screenSpacePosition)).ToList();

            return under.FirstOrDefault(p => !p.Fine && selection.Contains(p))
                   ?? under.OrderBy(p => p.Drawable.ScreenSpaceDrawQuad.AABBFloat.Area).FirstOrDefault();
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button != MouseButton.Left) return true;

            Piece piece = pieceAt(e.ScreenSpaceMousePosition);

            if (piece == null)
            {
                if (!e.ControlPressed) selection.Clear();
                return true;
            }

            if (e.ControlPressed)
            {
                // Adds the piece to the group or takes it out; nothing moves.
                if (!selection.Remove(piece)) selection.Add(piece);
                return true;
            }

            if (!selection.Contains(piece))
            {
                selection.Clear();
                selection.Add(piece);
            }

            dragged = piece;
            dragMoved = false;
            dragStartMouse = mousePixels(e.ScreenSpaceMousePosition);
            dragStartPositions = selection.ToDictionary(p => p, positionOf);
            axisLocked = false;
            lockedToX = null;

            return true;
        }

        protected override bool OnMouseMove(MouseMoveEvent e)
        {
            hovered = pieceAt(e.ScreenSpaceMousePosition);

            if (dragged == null) return true;

            Vector2 mouse = mousePixels(e.ScreenSpaceMousePosition);

            if (!dragMoved)
            {
                // Selecting does not move anything.
                if ((mouse - dragStartMouse).Length < click_tolerance) return true;

                dragMoved = true;
                remember();
            }

            if (e.ShiftPressed && !axisLocked)
            {
                // The lock starts from where the pieces are now, and the next movement picks the axis.
                axisLocked = true;
                lockedToX = null;
                lockMouse = mouse;
                lockPositions = selection.ToDictionary(p => p, positionOf);
            }
            else if (!e.ShiftPressed && axisLocked)
            {
                // Letting go of Shift carries on freely from where the lock left the pieces.
                axisLocked = false;
                lockedToX = null;
                dragStartMouse = mouse;
                dragStartPositions = selection.ToDictionary(p => p, positionOf);
            }

            Vector2 moved;
            Dictionary<Piece, Vector2> from;

            if (axisLocked)
            {
                moved = mouse - lockMouse;
                from = lockPositions;

                if (lockedToX == null && moved.Length >= click_tolerance)
                    lockedToX = Math.Abs(moved.X) >= Math.Abs(moved.Y);

                if (lockedToX == true) moved.Y = 0;
                else if (lockedToX == false) moved.X = 0;
                else moved = Vector2.Zero;
            }
            else
            {
                moved = mouse - dragStartMouse;
                from = dragStartPositions;
            }

            moved += snap(from[dragged] + moved, sizeOf(dragged), lockedToX != false, lockedToX != true);

            foreach (var (piece, start) in from)
                moveTo(piece, start + moved);

            return true;
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            if (dragged == null || e.Button != MouseButton.Left) return;

            if (dragMoved) save(selection);

            dragged = null;
            axisLocked = false;
            lockedToX = null;
            snapLineX = snapLineY = null;
        }

        protected override bool OnScroll(ScrollEvent e)
        {
            Piece piece = pieceAt(e.ScreenSpaceMousePosition);

            if (piece != null && e.ScrollDelta.Y != 0)
            {
                remember();
                resize(new[] { piece }, Math.Sign(e.ScrollDelta.Y) * 0.05f);
            }

            return true;
        }

        // Nothing else should act on clicks meant for the editor.
        protected override bool OnClick(ClickEvent e) => true;
        protected override bool OnDoubleClick(DoubleClickEvent e) => true;

        #endregion

        #region Snapping

        /// <summary>
        /// How much further a piece should move to bring its start, middle or end onto the
        /// screen's edges or middle, or onto those of a piece that is not being moved.
        /// </summary>
        /// <param name="position">Where the piece's bottom-left corner would be.</param>
        private Vector2 snap(Vector2 position, Vector2 size, bool alongX, bool alongY)
        {
            snapLineX = snapLineY = null;

            if (!snapping) return Vector2.Zero;

            var targetsX = new List<float> { 0, pixels.X / 2, pixels.X };
            var targetsY = new List<float> { 0, pixels.Y / 2, pixels.Y };

            foreach (var other in pieces.Where(p => !selection.Contains(p)))
            {
                Vector2 corner = positionOf(other);
                Vector2 otherSize = sizeOf(other);

                targetsX.AddRange(new[] { corner.X, corner.X + otherSize.X / 2, corner.X + otherSize.X });
                targetsY.AddRange(new[] { corner.Y - otherSize.Y, corner.Y - otherSize.Y / 2, corner.Y });
            }

            Vector2 pull = Vector2.Zero;

            // A piece's own middle on the screen's middle comes before every other match.
            float toCentreX = pixels.X / 2 - (position.X + size.X / 2);
            float toCentreY = pixels.Y / 2 - (position.Y - size.Y / 2);

            if (alongX && Math.Abs(toCentreX) <= centre_snap_distance)
            {
                pull.X = toCentreX;
                snapLineX = pixels.X / 2;
            }
            else if (alongX && nearest(new[] { position.X, position.X + size.X / 2, position.X + size.X }, targetsX) is (float byX, float lineX))
            {
                pull.X = byX;
                snapLineX = lineX;
            }

            if (alongY && Math.Abs(toCentreY) <= centre_snap_distance)
            {
                pull.Y = toCentreY;
                snapLineY = pixels.Y / 2;
            }
            else if (alongY && nearest(new[] { position.Y - size.Y, position.Y - size.Y / 2, position.Y }, targetsY) is (float byY, float lineY))
            {
                pull.Y = byY;
                snapLineY = lineY;
            }

            return pull;
        }

        private static (float by, float line)? nearest(float[] own, List<float> targets)
        {
            (float by, float line)? best = null;

            foreach (float edge in own)
            {
                foreach (float target in targets)
                {
                    float by = target - edge;

                    if (Math.Abs(by) <= snap_distance && (best == null || Math.Abs(by) < Math.Abs(best.Value.by)))
                        best = (by, target);
                }
            }

            return best;
        }

        #endregion

        #region Keys

        // The game binds many of these keys itself, and takes them before anything on the
        // screen is asked, so they are read from the keyboard's state instead.
        protected override bool OnKeyDown(KeyDownEvent e) => true;

        private readonly HashSet<Key> downKeys = new HashSet<Key>();

        private void readKeys()
        {
            var keys = GetContainingInputManager()?.CurrentState.Keyboard.Keys;
            if (keys == null) return;

            bool shift = keys.IsPressed(Key.ShiftLeft) || keys.IsPressed(Key.ShiftRight);
            var now = new HashSet<Key>(keys);

            foreach (Key key in now)
            {
                if (downKeys.Add(key)) keyDown(key, shift);
            }

            foreach (Key key in downKeys.ToList())
            {
                if (now.Contains(key)) continue;

                downKeys.Remove(key);
                heldKeys.Remove(key);
            }

            shiftHeld = shift;
        }

        private void keyDown(Key key, bool shift)
        {
            shiftHeld = shift;

            switch (key)
            {
                case Key.Left:
                case Key.Right:
                case Key.Up:
                case Key.Down:
                case Key.Plus:
                case Key.KeypadPlus:
                case Key.Minus:
                case Key.KeypadMinus:
                    // A burst of presses of one key is one step to undo.
                    remember();
                    heldKeys.Add(key);
                    nextRepeat = repeatClock.Elapsed.TotalMilliseconds + 350;
                    act(key);
                    break;

                case Key.S:
                    snapping = !snapping;
                    break;

                case Key.C:
                    // Straight onto the middle of the screen: across, or with Shift, up and down.
                    remember();
                    centre(shift);
                    break;

                case Key.Tab:
                    selectNext(shift ? -1 : 1);
                    break;

                case Key.Delete:
                    remember();
                    reset(shift ? pieces : selection.ToList());
                    break;

                case Key.BackSpace:
                    if (shift)
                    {
                        remember();
                        apply(atStart);
                    }
                    else if (undo.Count > 0)
                    {
                        apply(undo[^1]);
                        undo.RemoveAt(undo.Count - 1);
                    }

                    break;

                case Key.Escape:
                    host.Exit();
                    break;
            }

        }

        private void repeatHeldKeys()
        {
            if (heldKeys.Count == 0) return;

            double now = repeatClock.Elapsed.TotalMilliseconds;
            if (now < nextRepeat) return;

            nextRepeat = now + 35;

            foreach (Key key in heldKeys.ToList())
                act(key);
        }

        private void act(Key key)
        {
            float step = shiftHeld ? 10 : 1;

            switch (key)
            {
                case Key.Left: nudge(new Vector2(-step, 0)); break;
                case Key.Right: nudge(new Vector2(step, 0)); break;
                case Key.Up: nudge(new Vector2(0, -step)); break;
                case Key.Down: nudge(new Vector2(0, step)); break;

                case Key.Plus:
                case Key.KeypadPlus:
                    resize(selection.ToList(), step / 100);
                    break;

                case Key.Minus:
                case Key.KeypadMinus:
                    resize(selection.ToList(), -step / 100);
                    break;
            }
        }

        private void nudge(Vector2 by)
        {
            foreach (var piece in selection)
            {
                // From a whole pixel, so that a pixel's step lands on a whole pixel.
                Vector2 position = positionOf(piece);
                moveTo(piece, new Vector2(MathF.Round(position.X), MathF.Round(position.Y)) + by);
            }

            save(selection);
        }

        private void centre(bool vertically)
        {
            foreach (var piece in selection)
            {
                Vector2 position = positionOf(piece);
                Vector2 size = sizeOf(piece);

                if (vertically) position.Y = (pixels.Y + size.Y) / 2;
                else position.X = (pixels.X - size.X) / 2;

                moveTo(piece, position);
            }

            save(selection);
        }

        private void resize(IReadOnlyCollection<Piece> which, float by)
        {
            foreach (var piece in which)
            {
                float scale = MathF.Round(Math.Clamp(piece.Drawable.Scale.X + by * (piece.Fine ? 0.1f : 1), min_scale, max_scale), 3);

                Vector2 corner = positionOf(piece);
                Vector2 before = sizeOf(piece);

                piece.Drawable.Scale = new Vector2(scale);

                // A piece grows away from the corner it is placed by; the field, about its middle.
                if (piece.Fine)
                {
                    Vector2 after = sizeOf(piece);
                    corner += new Vector2((before.X - after.X) / 2, (after.Y - before.Y) / 2);
                }

                moveTo(piece, corner);
            }

            save(which);
        }

        private void reset(IReadOnlyCollection<Piece> which)
        {
            foreach (var piece in which)
            {
                piece.Drawable.Position = piece.DefaultPosition;
                piece.Drawable.Scale = Vector2.One;
                HudLayout.Reset(piece.Name);
            }
        }

        private void selectNext(int direction)
        {
            if (pieces.Count == 0) return;

            int current = selection.Count > 0 ? pieces.IndexOf(selection.First()) : -1;
            int next = ((current + direction) % pieces.Count + pieces.Count) % pieces.Count;

            selection.Clear();
            selection.Add(pieces[next]);
        }

        #endregion

        #region Self-test

        /// <summary>
        /// With OSU_RR_EDIT_SELFTEST set, the editor works through a list of keys and drags by
        /// itself, through the same handlers real input reaches, and prints where the pieces
        /// end up after each. Nothing is saved to the layout file meanwhile.
        /// </summary>
        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Tells the window that started this that there was something to edit.
            Console.WriteLine("@editing");

            if (Environment.GetEnvironmentVariable("OSU_RR_EDIT_SELFTEST") == null) return;

            HudLayout.ReadOnly = true;
            Scheduler.AddDelayed(runSelfTest, 1500);
        }

        private void runSelfTest()
        {
            var manager = GetContainingInputManager();

            void report(string step)
            {
                Piece piece = selection.FirstOrDefault() ?? pieces[0];
                Vector2 position = positionOf(piece);
                Vector2 size = sizeOf(piece);
                Console.WriteLine($"@selftest {step}: {piece.Name} x={position.X:0.0} top={position.Y - size.Y:0.0} scale={piece.Drawable.Scale.X:0.00} selected={selection.Count} snapX={snapLineX?.ToString("0") ?? "-"} snapY={snapLineY?.ToString("0") ?? "-"} lock={(lockedToX == null ? "-" : lockedToX == true ? "x" : "y")}");
            }

            osu.Framework.Input.States.InputState state(Vector2 pixel, bool shift = false, bool control = false)
            {
                var copy = new osu.Framework.Input.States.InputState();
                copy.Mouse.Position = ToScreenSpace(Vector2.Divide(pixel, pixels) * DrawSize);
                if (shift) copy.Keyboard.Keys.SetPressed(Key.ShiftLeft, true);
                if (control) copy.Keyboard.Keys.SetPressed(Key.ControlLeft, true);
                return copy;
            }

            void key(Key which, bool shift = false)
            {
                keyDown(which, shift);
                heldKeys.Remove(which);
            }

            void press(Vector2 at, bool control = false) => TriggerEvent(new MouseDownEvent(state(at, control: control), MouseButton.Left, ToScreenSpace(Vector2.Divide(at, pixels) * DrawSize)));
            void move(Vector2 to, bool shift = false) => TriggerEvent(new MouseMoveEvent(state(to, shift)));
            void release(Vector2 at) => TriggerEvent(new MouseUpEvent(state(at), MouseButton.Left, ToScreenSpace(Vector2.Divide(at, pixels) * DrawSize)));

            Vector2 centreOf(Piece piece)
            {
                Vector2 position = positionOf(piece);
                Vector2 size = sizeOf(piece);
                return new Vector2(position.X + size.X / 2, position.Y - size.Y / 2);
            }

            selection.Clear();
            selection.Add(pieces[0]);
            reset(pieces);
            report("start");

            key(Key.Right); report("Right");
            key(Key.Right, true); report("Shift+Right");
            key(Key.Down); report("Down");
            key(Key.Up, true); report("Shift+Up");
            key(Key.Plus); report("Plus");
            key(Key.Minus, true); report("Shift+Minus");
            key(Key.BackSpace); report("Backspace");
            key(Key.BackSpace); report("Backspace");
            key(Key.Tab); report("Tab");
            key(Key.Tab, true); report("Shift+Tab");

            // A free drag, with snapping off so the distance is exact.
            key(Key.S);
            Vector2 grab = centreOf(pieces[0]);
            press(grab); move(grab + new Vector2(2, 0)); report("press, 2px (no move yet)");
            move(grab + new Vector2(300, 200)); report("drag +300,+200");
            move(grab + new Vector2(300, 200), true); move(grab + new Vector2(420, 230), true); report("Shift drag +120,+30 (x only)");
            move(grab + new Vector2(420, 230)); move(grab + new Vector2(430, 260)); report("Shift up, +10,+30");
            release(grab + new Vector2(430, 260)); report("release");
            key(Key.BackSpace); report("Backspace (whole drag)");

            // Snapping: bring the piece's middle near the screen's middle.
            key(Key.S);
            grab = centreOf(pieces[0]);
            press(grab); move(new Vector2(pixels.X / 2 + 5, grab.Y + 100)); report("drag to 5px off centre, snap on");
            release(grab);

            if (pieces.Count > 1)
            {
                press(centreOf(pieces[1]), true); release(centreOf(pieces[1])); report("Ctrl+click second");
                Vector2 second = positionOf(pieces[1]);
                key(Key.Left, true);
                Console.WriteLine($"@selftest group Shift+Left: second moved by {positionOf(pieces[1]).X - second.X:0.0}");
            }

            selection.Clear();
            selection.Add(pieces[^1]);
            key(Key.C);
            { Vector2 c = centreOf(pieces[^1]); Console.WriteLine($"@selftest C on {pieces[^1].Name}: centre x={c.X:0.0}"); }
            key(Key.C, true);
            { Vector2 c = centreOf(pieces[^1]); Console.WriteLine($"@selftest Shift+C: centre y={c.Y:0.0}"); }
            key(Key.S); key(Key.Left, true); key(Key.S);
            grab = centreOf(pieces[^1]);
            press(grab); move(grab + new Vector2(22, 60)); report("drag 12px off centre x (pulled to it)");
            { Vector2 c = centreOf(pieces[^1]); Console.WriteLine($"@selftest   centre x={c.X:0.0}"); }
            release(grab);

            key(Key.Delete); report("Delete");
            key(Key.BackSpace, true); report("Shift+Backspace");
            Console.WriteLine("@selftest done");
            host.Exit();
        }

        #endregion

        #region Undo and saving

        private Dictionary<Piece, (Vector2 position, float scale)> capture() =>
            pieces.ToDictionary(p => p, p => (p.Drawable.Position, p.Drawable.Scale.X));

        /// <summary>Keep the layout as it is now, to come back to.</summary>
        private void remember()
        {
            undo.Add(capture());
            if (undo.Count > undo_limit) undo.RemoveAt(0);
        }

        private void apply(Dictionary<Piece, (Vector2 position, float scale)> layout)
        {
            foreach (var (piece, (position, scale)) in layout)
            {
                piece.Drawable.Position = position;
                piece.Drawable.Scale = new Vector2(scale);
            }

            save(pieces);
        }

        private static void save(IEnumerable<Piece> which)
        {
            foreach (var piece in which)
            {
                HudLayout.Set(piece.Name, new HudLayout.Placement
                {
                    X = piece.Drawable.Position.X,
                    Y = piece.Drawable.Position.Y,
                    Scale = piece.Drawable.Scale.X,
                });
            }
        }

        #endregion
    }
}
