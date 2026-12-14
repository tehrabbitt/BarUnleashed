// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;

namespace BarUnleashed.App.Tests;

/// <summary>Runs the real app headless against the in-process simulator and checks that a frame was rendered.</summary>
public class HeadlessSmokeTests
{
    private static (int Exit, string Output) RunApp(params string[] args)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "BarUnleashed.dll");
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(dll);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(60_000)) { p.Kill(true); return (-1, "timeout"); }
        return (p.ExitCode, output.Result);
    }

    [Theory]
    [InlineData("home", "default")]
    [InlineData("timer", "rest-phase")]
    [InlineData("about", "default")]
    public void Page_renders_with_live_data(string page, string scenario)
    {
        var file = Path.Combine(Path.GetTempPath(), $"bu-smoke-{page}-{Guid.NewGuid():N}.png");
        var (exit, output) = RunApp("--sim", scenario, "--screen", page, "--size", "1024x700", "--wait", "0.5", "--screenshot", file);
        Assert.True(exit == 0, output);
        Assert.Contains($"page {page}", output);
        var bytes = File.ReadAllBytes(file);
        Assert.True(bytes.Length > 10_000);
        Assert.Equal(0x89, bytes[0]);
        File.Delete(file);
    }
}
