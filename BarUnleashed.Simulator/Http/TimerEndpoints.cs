// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Simulator;

public static class TimerEndpoints
{
    public static void Register(ApiRouter r)
    {
        r.Map("GET", "/api/busy/snapshot", "4.1.0", c => SystemEndpoints.Locked(c, s => Reply.Json(s.Timer.ToJson())));

        r.Map("PUT", "/api/busy/snapshot", "4.1.0", async c =>
        {
            var snap = TimerRules.ParseSnapshot(await c.ReadJsonAsync());
            if (snap == null) return Reply.BadRequest("Failed to parse snapshot");
            lock (c.State.Sync)
            {
                return c.State.ApplySnapshot(snap) == DeviceState.SnapshotResult.TooFarAhead
                    ? Reply.BadRequest("Failed to parse snapshot")
                    : Reply.Ok();
            }
        });

        r.Map("GET", "/api/busy/profiles/{slot}", "11.0.0", c =>
        {
            string slot = c.RouteValues["slot"];
            if (slot is not ("busy" or "custom")) return Reply.BadRequest("Invalid profile slot name");
            return SystemEndpoints.Locked(c, s => Reply.Json((slot == "busy" ? s.BusyProfile : s.CustomProfile).ToJson()));
        });

        r.Map("PUT", "/api/busy/profiles/{slot}", "11.0.0", async c =>
        {
            string slot = c.RouteValues["slot"];
            if (slot is not ("busy" or "custom")) return Reply.BadRequest("Invalid profile slot name");
            var p = TimerRules.ParseProfile(await c.ReadJsonAsync(), slot);
            if (p == null) return Reply.BadRequest("Failed to parse profile");
            lock (c.State.Sync) c.State.ApplyProfile(slot, p);
            return Reply.Ok();
        });
    }
}
