namespace DentalImageMaker.Main.Prompts;

/// <summary>
/// 숫자만 다르고 문장 틀이 같은 각도 선택지를 계산으로 만든다.
/// 기록에서 얻은 교훈(각도는 숫자를 넣은 별도 문장이어야 반영된다, 회전된 얼굴은 NOT upright 로 못 박는다,
/// 이마·턱이 화면 어디를 향하는지 함께 적는다)이 여기 한 곳에 모여 있어 모든 각도에 똑같이 적용된다.
/// </summary>
public static class AngleOptions
{
    // ---------- 치과 시계(입안 보는 방향) ----------

    private const string ClockLegend =
        "(12 = behind the top of the head, 6 = toward the feet, 9 = the patient's right, 3 = the patient's left)";

    // 6시에서 떨어진 칸 수(0~6) → 카메라 자리. {side} 는 환자 기준 left/right.
    private static readonly string[] ClockPlaces =
    [
        "near the patient's chest, facing the face",
        "near the patient's chest, slightly to the patient's {side}",
        "diagonally toward the feet on the patient's {side} side",
        "directly at the patient's {side} side",
        "diagonally behind the head on the patient's {side} side",
        "standing behind the patient's head, slightly to the patient's {side}",
        "directly behind the top of the patient's head",
    ];

    // 화면 위쪽에서 시계 방향으로 잰 각도(30° 단위) → 화면 속 방향.
    private static readonly string[] FrameDirections =
    [
        "the top edge",
        "the top edge, slightly right of center",
        "the top-right corner",
        "the right edge",
        "the bottom-right corner",
        "the bottom edge, slightly right of center",
        "the bottom edge",
        "the bottom edge, slightly left of center",
        "the bottom-left corner",
        "the left edge",
        "the top-left corner",
        "the top edge, slightly left of center",
    ];

    /// <summary>
    /// 치과 시계 N시(1~12)에서 높이 내려다본 입안. 카메라가 6시(발 쪽)에서 멀어질수록 얼굴이 화면에서 돌아간다:
    /// 1~5시는 시계 방향, 7~11시는 반시계 방향으로 (6−N)×30°, 12시는 180°.
    /// </summary>
    public static PromptOption DentalClock(int hour, string label)
    {
        if (hour is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(hour));

        var offset = hour == 12 ? 6 : Math.Abs(hour - 6);
        var side = hour < 6 ? "left" : "right";
        var place = ClockPlaces[offset].Replace("{side}", side);

        // 이마가 향하는 방향 = 화면 위쪽에서 시계 방향으로 돈 각도. 12시는 180°, 7~11시는 음수(반시계).
        var clockwise = hour == 12 ? 180 : (6 - hour) * 30;
        var degrees = Math.Abs(clockwise);
        var rotation = degrees switch
        {
            0 => "The face is upright in the picture, not rotated.",
            180 => "The face is completely upside down in the picture, rotated 180 degrees.",
            _ => $"The whole face is rotated about {degrees} degrees {(clockwise > 0 ? "clockwise" : "counter-clockwise")} in the picture, NOT upright.",
        };
        if (degrees is >= 150 and < 180)
            rotation += " The face appears almost upside down: the chin is near the top of the frame, higher than the forehead.";

        var forehead = FrameDirection(clockwise);
        var chin = FrameDirection(clockwise + 180);

        return new(
            hour == 12 ? "mview.head_12" : $"mview.clock_{hour}",
            $"{hour}시 · {label}",
            $"Mouth view from the {hour} o'clock position of the dental clock {ClockLegend}: " +
            $"the camera is {place}, high above, looking down at the reclined patient's face and wide-open mouth. " +
            $"{rotation} The forehead and the top of the head point toward {forehead} of the frame and the chin points toward {chin} of the frame.");
    }

    private static string FrameDirection(int clockwiseDegrees) =>
        FrameDirections[(clockwiseDegrees % 360 + 360) % 360 / 30];

    // ---------- 고개 돌림(정수리–목 축) ----------

    /// <summary>정면(0°). 어느 쪽으로도 돌리지 않음.</summary>
    public static PromptOption HeadTurnStraight() => new(
        "roll.0", "정면 (0°)",
        "Head rotation: the patient's head faces straight ahead, not turned to either side — the nose points straight forward " +
        "(straight up at the ceiling when lying down) and both cheeks are equally visible.");

    /// <summary>환자 기준 오른쪽(toRight) 또는 왼쪽으로 degrees 만큼 고개를 돌림. 90° 는 완전한 옆얼굴.</summary>
    public static PromptOption HeadTurn(bool toRight, int degrees)
    {
        var (turn, other, sideKo, keySide) = toRight
            ? ("right", "left", "오른쪽", "r")
            : ("left", "right", "왼쪽", "l");

        var result = degrees >= 90
            ? $" — a full side profile, the {other} cheek and {other} ear face straight forward (up at the ceiling when lying down) " +
              $"and the {turn} ear rests against the headrest."
            : $"; the {other} cheek becomes more visible and the {turn} cheek turns away.";

        return new(
            $"roll.{keySide}{degrees}",
            $"환자 {sideKo}으로 {degrees}°",
            $"Head rotation: the patient turns the head about {degrees} degrees toward the patient's own {turn} side, " +
            "rotating around the axis that runs from the top of the head down through the neck (like shaking the head no), " +
            $"from facing straight ahead{result} The head is turned, not tilted toward the shoulder.");
    }
}
