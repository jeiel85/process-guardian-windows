using System.ComponentModel;

namespace ProcessGuardian
{
    public enum ProcessMatch
    {
        /// <summary>같은 경로의 프로세스가 없다 — 재시작 대상.</summary>
        NotRunning,
        /// <summary>같은 경로의 프로세스를 확인했다.</summary>
        Running,
        /// <summary>
        /// 같은 이름의 프로세스가 있으나 권한 부족으로 경로를 확인하지 못했다.
        /// 재시작하면 중복 실행될 수 있으므로 실행 중으로 취급한다.
        /// </summary>
        Unverifiable,
    }

    /// <summary>
    /// 감시 대상 경로와 같은 이름의 프로세스 목록을 비교해 실행 여부를 판정한다.
    /// 경로 조회 실패를 "실행 안 됨"으로 보면, 관리자 권한·다른 사용자로 실행 중인 대상을
    /// 감시 주기마다 다시 실행하는 중복 실행이 생기므로 접근 거부는 별도 상태로 돌려준다.
    /// </summary>
    public static class ProcessPathMatcher
    {
        public static ProcessMatch Evaluate<T>(string targetPath, IEnumerable<T> candidates, Func<T, string?> resolveImagePath)
        {
            string target = Normalize(targetPath);
            bool unverifiable = false;

            foreach (var candidate in candidates)
            {
                string? imagePath;
                try
                {
                    imagePath = resolveImagePath(candidate);
                }
                catch (InvalidOperationException)
                {
                    // 조회 사이에 프로세스가 종료됨 — 후보에서 제외.
                    continue;
                }
                catch (Win32Exception)
                {
                    unverifiable = true;
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    unverifiable = true;
                    continue;
                }

                if (string.IsNullOrEmpty(imagePath))
                {
                    unverifiable = true;
                    continue;
                }

                if (string.Equals(Normalize(imagePath), target, StringComparison.OrdinalIgnoreCase))
                    return ProcessMatch.Running;
            }

            return unverifiable ? ProcessMatch.Unverifiable : ProcessMatch.NotRunning;
        }

        /// <summary>상대 경로·"\..\"·슬래시 차이를 없애 같은 파일이면 같은 문자열이 되게 한다.</summary>
        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            try
            {
                return Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return path.Trim();
            }
        }
    }
}
