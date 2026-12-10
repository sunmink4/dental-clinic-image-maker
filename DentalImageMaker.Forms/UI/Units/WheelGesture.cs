using System.Windows.Input;

namespace DentalImageMaker.Forms.UI.Units;

/// <summary>
/// 마우스 휠 위 · 아래를 따로 구분하는 제스처(기본 MouseGesture 의 WheelClick 은 방향을 모른다).
/// 장 수 스피너처럼 휠로 값을 올리고 내릴 때 MouseBinding 에 쓴다.
/// </summary>
public sealed class WheelGesture : MouseGesture
{
    public static WheelGesture Up { get; } = new(true);
    public static WheelGesture Down { get; } = new(false);

    private readonly bool _up;

    private WheelGesture(bool up) : base(MouseAction.WheelClick) => _up = up;

    public override bool Matches(object targetElement, InputEventArgs inputEventArgs)
        => inputEventArgs is MouseWheelEventArgs wheel && (_up ? wheel.Delta > 0 : wheel.Delta < 0);
}
