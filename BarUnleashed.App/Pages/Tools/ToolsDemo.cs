// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;

namespace BarUnleashed.App.Pages.Tools;

/// <summary>--demo states for screenshots of the Tools page (simulator only).</summary>
internal static class ToolsDemo
{
    public static async Task RunAsync(ToolsPageViewModel vm, string demo, CancellationToken ct)
    {
        if (!demo.StartsWith("tools", StringComparison.Ordinal) || !vm.Session.IsConnected) return;
        var files = vm.Files;
        switch (demo)
        {
            case "tools-files-user" or "tools-files-transfer" or "tools-files-rename" or "tools-files-delete" or "tools-files-drag":
                await files.NavigateAsync(StoragePaths.UserAssets + "/sim.example.clock");
                if (demo == "tools-files-transfer") files.ShowTransfer(string.Format(ToolsStrings.FilesUploading, "background.png"), 63);
                if (demo == "tools-files-drag") files.IsDragOver = true;
                var entry = files.Entries.FirstOrDefault(e => !e.IsDirectory) ?? files.Entries.FirstOrDefault();
                if (demo == "tools-files-rename" && files.Entries.FirstOrDefault() is { } d) _ = files.RenameCommand.ExecuteAsync(d);
                if (demo == "tools-files-delete" && entry is not null) _ = files.DeleteCommand.ExecuteAsync(entry);
                break;
            case "tools-files-system":
                await files.NavigateAsync("/ext/apps_assets/shared/sounds");
                break;
            case "tools-console" or "tools-console-error":
                vm.Console.Method = "GET";
                vm.Console.Path = demo == "tools-console" ? "/api/status" : "/api/apps/settings?app_id=sim.example.counter";
                await vm.Console.SendCommand.ExecuteAsync(null);
                if (demo == "tools-console")
                {
                    vm.Console.Path = "/api/name";
                    await vm.Console.SendCommand.ExecuteAsync(null);
                    vm.Console.Path = "/api/status";
                    await vm.Console.SendCommand.ExecuteAsync(null);
                }
                break;
        }
    }
}
