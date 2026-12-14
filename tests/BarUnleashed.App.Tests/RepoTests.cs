// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Tests;

internal static class RepoPaths
{
    public static string Src
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d is not null && !File.Exists(Path.Combine(d.FullName, "BarUnleashed.slnx"))) d = d.Parent;
            return d?.FullName ?? throw new DirectoryNotFoundException("src root not found");
        }
    }

    public static string App => Path.Combine(Src, "BarUnleashed.App");
}

public class RepoTests
{
    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml") || f.EndsWith(".md") || f.EndsWith(".py") || f.EndsWith(".csproj"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    [Fact]
    public void App_sources_start_with_the_spdx_line()
    {
        foreach (var f in SourceFiles(RepoPaths.App).Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml") || f.EndsWith(".py")))
            Assert.Contains("SPDX-License-Identifier: GPL-3.0-or-later", File.ReadLines(f).First());
    }

    [Fact]
    public void App_files_contain_no_long_dashes()
    {
        foreach (var f in SourceFiles(RepoPaths.App).Concat(SourceFiles(Path.Combine(RepoPaths.Src, "tests", "BarUnleashed.App.Tests"))))
        {
            var text = File.ReadAllText(f);
            Assert.False(text.Contains((char)0x2013) || text.Contains((char)0x2014), $"long dash in {f}");
        }
    }
}
