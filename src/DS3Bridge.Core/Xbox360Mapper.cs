using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DS3Bridge;

public sealed class Xbox360Mapper
{
    private const double StickDeadzone = 0.15;
    private PadState _last;
    private bool _hasLast;

    public bool Apply(IXbox360Controller pad, Ds3Input input)
    {
        var next = PadState.FromInput(input);
        if (_hasLast && next.Equals(_last))
            return false;

        PadState.ApplyDiff(pad, _last, next, forceAll: !_hasLast);
        pad.SubmitReport();
        _last = next;
        _hasLast = true;
        return true;
    }

    public void Reset(IXbox360Controller pad)
    {
        var neutral = default(PadState);
        if (!_hasLast || !neutral.Equals(_last))
        {
            PadState.ApplyDiff(pad, _last, neutral, forceAll: true);
            pad.SubmitReport();
        }
        _last = neutral;
        _hasLast = true;
    }

    private static (short x, short y) MapStick(byte rawX, byte rawY, bool invertY)
    {
        double nx = (rawX - 127.5) / 127.5;
        double ny = (rawY - 127.5) / 127.5;
        if (invertY) ny = -ny;

        double magnitude = Math.Sqrt(nx * nx + ny * ny);
        if (magnitude <= StickDeadzone)
            return (0, 0);

        double scale = (magnitude - StickDeadzone) / (1.0 - StickDeadzone) / magnitude;
        if (scale > 1.0) scale = 1.0;
        nx *= scale;
        ny *= scale;

        short sx = (short)Math.Clamp((int)Math.Round(nx * 32767.0), short.MinValue, short.MaxValue);
        short sy = (short)Math.Clamp((int)Math.Round(ny * 32767.0), short.MinValue, short.MaxValue);
        return (sx, sy);
    }

    private struct PadState : IEquatable<PadState>
    {
        public bool A, B, X, Y;
        public bool LeftShoulder, RightShoulder;
        public bool Back, Start, Guide;
        public bool LeftThumb, RightThumb;
        public bool Up, Down, Left, Right;
        public short LeftX, LeftY, RightX, RightY;
        public byte LeftTrigger, RightTrigger;

        public static PadState FromInput(Ds3Input input)
        {
            var (lx, ly) = MapStick(input.LeftX, input.LeftY, invertY: true);
            var (rx, ry) = MapStick(input.RightX, input.RightY, invertY: true);
            var b = input.Buttons;
            return new PadState
            {
                A = (b & Ds3Buttons.Cross) != 0,
                B = (b & Ds3Buttons.Circle) != 0,
                X = (b & Ds3Buttons.Square) != 0,
                Y = (b & Ds3Buttons.Triangle) != 0,
                LeftShoulder = (b & Ds3Buttons.L1) != 0,
                RightShoulder = (b & Ds3Buttons.R1) != 0,
                Back = (b & Ds3Buttons.Select) != 0,
                Start = (b & Ds3Buttons.Start) != 0,
                Guide = (b & Ds3Buttons.Ps) != 0,
                LeftThumb = (b & Ds3Buttons.LeftStick) != 0,
                RightThumb = (b & Ds3Buttons.RightStick) != 0,
                Up = (b & Ds3Buttons.Up) != 0,
                Down = (b & Ds3Buttons.Down) != 0,
                Left = (b & Ds3Buttons.Left) != 0,
                Right = (b & Ds3Buttons.Right) != 0,
                LeftX = lx,
                LeftY = ly,
                RightX = rx,
                RightY = ry,
                LeftTrigger = input.LeftTrigger != 0
                    ? input.LeftTrigger
                    : ((b & Ds3Buttons.L2) != 0 ? (byte)255 : (byte)0),
                RightTrigger = input.RightTrigger != 0
                    ? input.RightTrigger
                    : ((b & Ds3Buttons.R2) != 0 ? (byte)255 : (byte)0),
            };
        }

        public static void ApplyDiff(IXbox360Controller pad, PadState old, PadState next, bool forceAll)
        {
            if (forceAll || old.A != next.A) pad.SetButtonState(Xbox360Button.A, next.A);
            if (forceAll || old.B != next.B) pad.SetButtonState(Xbox360Button.B, next.B);
            if (forceAll || old.X != next.X) pad.SetButtonState(Xbox360Button.X, next.X);
            if (forceAll || old.Y != next.Y) pad.SetButtonState(Xbox360Button.Y, next.Y);
            if (forceAll || old.LeftShoulder != next.LeftShoulder) pad.SetButtonState(Xbox360Button.LeftShoulder, next.LeftShoulder);
            if (forceAll || old.RightShoulder != next.RightShoulder) pad.SetButtonState(Xbox360Button.RightShoulder, next.RightShoulder);
            if (forceAll || old.Back != next.Back) pad.SetButtonState(Xbox360Button.Back, next.Back);
            if (forceAll || old.Start != next.Start) pad.SetButtonState(Xbox360Button.Start, next.Start);
            if (forceAll || old.Guide != next.Guide) pad.SetButtonState(Xbox360Button.Guide, next.Guide);
            if (forceAll || old.LeftThumb != next.LeftThumb) pad.SetButtonState(Xbox360Button.LeftThumb, next.LeftThumb);
            if (forceAll || old.RightThumb != next.RightThumb) pad.SetButtonState(Xbox360Button.RightThumb, next.RightThumb);
            if (forceAll || old.Up != next.Up) pad.SetButtonState(Xbox360Button.Up, next.Up);
            if (forceAll || old.Down != next.Down) pad.SetButtonState(Xbox360Button.Down, next.Down);
            if (forceAll || old.Left != next.Left) pad.SetButtonState(Xbox360Button.Left, next.Left);
            if (forceAll || old.Right != next.Right) pad.SetButtonState(Xbox360Button.Right, next.Right);
            if (forceAll || old.LeftX != next.LeftX) pad.SetAxisValue(Xbox360Axis.LeftThumbX, next.LeftX);
            if (forceAll || old.LeftY != next.LeftY) pad.SetAxisValue(Xbox360Axis.LeftThumbY, next.LeftY);
            if (forceAll || old.RightX != next.RightX) pad.SetAxisValue(Xbox360Axis.RightThumbX, next.RightX);
            if (forceAll || old.RightY != next.RightY) pad.SetAxisValue(Xbox360Axis.RightThumbY, next.RightY);
            if (forceAll || old.LeftTrigger != next.LeftTrigger) pad.SetSliderValue(Xbox360Slider.LeftTrigger, next.LeftTrigger);
            if (forceAll || old.RightTrigger != next.RightTrigger) pad.SetSliderValue(Xbox360Slider.RightTrigger, next.RightTrigger);
        }

        public bool Equals(PadState other) =>
            A == other.A && B == other.B && X == other.X && Y == other.Y &&
            LeftShoulder == other.LeftShoulder && RightShoulder == other.RightShoulder &&
            Back == other.Back && Start == other.Start && Guide == other.Guide &&
            LeftThumb == other.LeftThumb && RightThumb == other.RightThumb &&
            Up == other.Up && Down == other.Down && Left == other.Left && Right == other.Right &&
            LeftX == other.LeftX && LeftY == other.LeftY && RightX == other.RightX && RightY == other.RightY &&
            LeftTrigger == other.LeftTrigger && RightTrigger == other.RightTrigger;

        public override bool Equals(object? obj) => obj is PadState other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(A); hash.Add(B); hash.Add(X); hash.Add(Y);
            hash.Add(LeftShoulder); hash.Add(RightShoulder);
            hash.Add(Back); hash.Add(Start); hash.Add(Guide);
            hash.Add(LeftThumb); hash.Add(RightThumb);
            hash.Add(Up); hash.Add(Down); hash.Add(Left); hash.Add(Right);
            hash.Add(LeftX); hash.Add(LeftY); hash.Add(RightX); hash.Add(RightY);
            hash.Add(LeftTrigger); hash.Add(RightTrigger);
            return hash.ToHashCode();
        }
    }
}
