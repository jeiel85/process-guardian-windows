using System.ComponentModel;
using ProcessGuardian;
using Xunit;

namespace ProcessGuardian.Tests;

public class ProcessPathMatcherTests
{
    private const string Target = @"C:\Apps\Worker\worker.exe";

    // 후보 프로세스를 문자열로 흉내 낸다: 경로, "DENIED"(접근 거부), "EXITED"(조회 중 종료), "NULL"(경로 없음).
    private static string? Resolve(string candidate) => candidate switch
    {
        "DENIED" => throw new Win32Exception(5, "Access is denied."),
        "EXITED" => throw new InvalidOperationException("Process has exited."),
        "NULL" => null,
        _ => candidate,
    };

    [Fact]
    public void NoCandidates_IsNotRunning()
    {
        Assert.Equal(ProcessMatch.NotRunning, ProcessPathMatcher.Evaluate(Target, Array.Empty<string>(), Resolve));
    }

    [Fact]
    public void SamePath_IsRunning_IgnoringCaseAndSeparators()
    {
        var candidates = new[] { @"c:/apps/worker/WORKER.EXE" };
        Assert.Equal(ProcessMatch.Running, ProcessPathMatcher.Evaluate(Target, candidates, Resolve));
    }

    [Fact]
    public void SamePath_WithDotSegments_IsRunning()
    {
        var candidates = new[] { @"C:\Apps\Other\..\Worker\worker.exe" };
        Assert.Equal(ProcessMatch.Running, ProcessPathMatcher.Evaluate(Target, candidates, Resolve));
    }

    [Fact]
    public void SameNameDifferentFolder_IsNotRunning()
    {
        var candidates = new[] { @"C:\Other\worker.exe" };
        Assert.Equal(ProcessMatch.NotRunning, ProcessPathMatcher.Evaluate(Target, candidates, Resolve));
    }

    [Fact]
    public void AccessDenied_IsUnverifiable_NotNotRunning()
    {
        // 회귀: 예전에는 접근 거부를 삼켜 "실행 안 됨"으로 판정 → 감시 주기마다 중복 실행.
        var candidates = new[] { "DENIED" };
        Assert.Equal(ProcessMatch.Unverifiable, ProcessPathMatcher.Evaluate(Target, candidates, Resolve));
    }

    [Fact]
    public void EmptyPath_IsUnverifiable()
    {
        Assert.Equal(ProcessMatch.Unverifiable, ProcessPathMatcher.Evaluate(Target, new[] { "NULL" }, Resolve));
    }

    [Fact]
    public void AccessDeniedPlusVerifiedMatch_IsRunning()
    {
        var candidates = new[] { "DENIED", Target };
        Assert.Equal(ProcessMatch.Running, ProcessPathMatcher.Evaluate(Target, candidates, Resolve));
    }

    [Fact]
    public void ExitedDuringQuery_IsIgnored()
    {
        var candidates = new[] { "EXITED", @"C:\Other\worker.exe" };
        Assert.Equal(ProcessMatch.NotRunning, ProcessPathMatcher.Evaluate(Target, candidates, Resolve));
    }

    [Fact]
    public void UnexpectedResolverException_Propagates()
    {
        // 알 수 없는 오류를 삼키지 않는다 — 감시 루프가 로그로 남긴다.
        Assert.Throws<OutOfMemoryException>(() =>
            ProcessPathMatcher.Evaluate<string>(Target, new[] { "x" }, _ => throw new OutOfMemoryException()));
    }
}
