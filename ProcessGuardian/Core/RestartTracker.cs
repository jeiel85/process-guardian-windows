namespace ProcessGuardian
{
    /// <summary>
    /// 슬롯 하나의 재시작 백오프 상태.
    /// 재시작 시도는 Process.Start 성공 여부와 관계없이 "연속 재시작"으로 센다.
    /// 시작 직후 죽는 앱(크래시 루프)은 감시 주기에 실행 중으로 한 번도 관찰되지 않으므로,
    /// 시작 성공 때 카운터를 0으로 되돌리면 백오프가 영원히 걸리지 않는다.
    /// 카운터는 실행 중으로 관찰됐을 때(RecordRunning)만 초기화한다.
    /// </summary>
    public sealed class RestartTracker
    {
        public const int BackoffThreshold = 3;
        public const int BackoffIntervalMultiplier = 10;

        public int ConsecutiveRestarts { get; private set; }
        public bool IsBackingOff { get; private set; }
        public DateTime NextCheckTime { get; private set; } = DateTime.MinValue;

        /// <summary>백오프 대기 중이면 이번 감시 주기를 건너뛴다.</summary>
        public bool ShouldSkipCheck(DateTime now) => IsBackingOff && now < NextCheckTime;

        /// <summary>프로세스가 실행 중으로 관찰됨: 안정 상태로 보고 백오프를 푼다.</summary>
        public void RecordRunning()
        {
            ConsecutiveRestarts = 0;
            IsBackingOff = false;
            NextCheckTime = DateTime.MinValue;
        }

        /// <summary>대상이 바뀌었을 때(새 실행 파일 선택) 상태를 초기화한다.</summary>
        public void Reset() => RecordRunning();

        /// <summary>
        /// 재시작을 한 번 시도했음을 기록한다. 이번 시도로 임계값에 도달해 백오프에 들어가면 true.
        /// </summary>
        public bool RecordRestartAttempt(DateTime now, TimeSpan monitoringInterval)
        {
            ConsecutiveRestarts++;
            if (ConsecutiveRestarts < BackoffThreshold) return false;

            bool entering = !IsBackingOff;
            IsBackingOff = true;
            NextCheckTime = now + TimeSpan.FromTicks(monitoringInterval.Ticks * BackoffIntervalMultiplier);
            return entering;
        }
    }
}
