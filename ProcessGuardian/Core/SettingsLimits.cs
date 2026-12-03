namespace ProcessGuardian
{
    /// <summary>
    /// 설정값의 허용 범위. UI의 NumericUpDown 범위와 같다.
    /// 설정 파일·가져온 JSON 값이 범위를 벗어나면 NumericUpDown 생성 시 예외가 나거나
    /// 감시 루프의 Task.Delay가 0(무한 루프)·-1(무한 대기)·음수(예외)가 되므로, 모든 입력 경로에서 이 범위로 자른다.
    /// </summary>
    public static class SettingsLimits
    {
        public const int MinIntervalSec = 1;
        public const int MaxIntervalSec = 60;
        public const int MinMemoryMB = 512;
        public const int MaxMemoryMB = 16384;
        public const int MinHangTimeoutSec = 5;
        public const int MaxHangTimeoutSec = 300;
        public const int MinStartupDelaySec = 0;
        public const int MaxStartupDelaySec = 300;

        public static int ClampIntervalSec(int value) => Math.Clamp(value, MinIntervalSec, MaxIntervalSec);
        public static int ClampMemoryMB(int value) => Math.Clamp(value, MinMemoryMB, MaxMemoryMB);
        public static int ClampHangTimeoutSec(int value) => Math.Clamp(value, MinHangTimeoutSec, MaxHangTimeoutSec);
        public static int ClampStartupDelaySec(int value) => Math.Clamp(value, MinStartupDelaySec, MaxStartupDelaySec);
    }
}
