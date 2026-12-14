// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Pages.Lan;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Settings;
using BarUnleashed.Link.Discovery;
using BarUnleashed.Simulator;

namespace BarUnleashed.App.Tests;

/// <summary>Pairing view models against the in-process simulator in Wi-Fi and USB mode.</summary>
public sealed class LanPairingTests : IAsyncLifetime
{
    private const string Key = "12345678";
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"bu-lan-{Guid.NewGuid():N}.json");
    private readonly List<SimulatorHost> _hosts = [];
    private SettingsStore _store = null!;
    private LanPairing _pairing = null!;

    private sealed class TestProtector : ISecretProtector
    {
        public bool IsAvailable => true;
        public string Scheme => "test-reverse";
        public byte[] Protect(byte[] plaintext) => plaintext.Reverse().ToArray();
        public byte[] Unprotect(byte[] protectedData) => protectedData.Reverse().ToArray();
    }

    public Task InitializeAsync()
    {
        _store = new SettingsStore(_settingsFile, new TestProtector());
        _pairing = new LanPairing(new LanTokenBook(_store, _store.Save));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var h in _hosts) await h.DisposeAsync();
        File.Delete(_settingsFile);
    }

    private async Task<SimulatorHost> StartAsync(string transport, string access, string? key = null)
    {
        var host = await SimulatorHost.StartAsync(new SimulatorOptions
        {
            Urls = "http://127.0.0.1:0",
            Transport = transport,
            AccessMode = access,
            AccessKey = key,
        });
        _hosts.Add(host);
        return host;
    }

    private static Uri Base(SimulatorHost h) => new(h.Url.TrimEnd('/') + "/");

    [Fact]
    public async Task Connect_over_wifi_to_a_locked_bar_explains_access_is_off()
    {
        var sim = await StartAsync("wifi", "disabled");
        var vm = new LanConnectViewModel(_pairing, Base(sim), "Desk", storedToken: null);

        await vm.StartAsync();

        Assert.Equal(LanConnectState.Locked, vm.State);
        Assert.True(vm.IsLocked);
        Assert.False(vm.ShowSecret);
        Assert.Empty(_pairing.Tokens.PairedSerials);
    }

    [Fact]
    public async Task Connect_over_wifi_with_a_wrong_key_shows_the_wrong_password_state()
    {
        var sim = await StartAsync("wifi", "key", Key);
        var vm = new LanConnectViewModel(_pairing, Base(sim), "Desk", storedToken: null);

        await vm.StartAsync();
        Assert.Equal(LanConnectState.NeedsSecret, vm.State);

        vm.Secret = "wrong999";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(LanConnectState.WrongSecret, vm.State);
        Assert.True(vm.IsWrong);
        Assert.True(vm.CanSubmit);
        lock (sim.State.Sync) Assert.Empty(sim.State.Tokens);
    }

    [Fact]
    public async Task Connect_over_wifi_with_the_key_mints_and_stores_a_token_for_this_pc()
    {
        var sim = await StartAsync("wifi", "key", Key);
        DeviceEndpoint? connected = null;
        var vm = new LanConnectViewModel(_pairing, Base(sim), "Desk", storedToken: null, onConnected: ep => { connected = ep; return Task.CompletedTask; });

        await vm.StartAsync();
        vm.Secret = Key;
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(LanConnectState.Connected, vm.State);
        Assert.True(vm.TokenSaved);
        Assert.NotNull(connected);
        Assert.Equal(TransportKind.Lan, connected!.Transport);
        Assert.False(string.IsNullOrEmpty(connected.SerialNumber));
        Assert.NotEqual(Key, connected.Token);

        string minted;
        lock (sim.State.Sync)
        {
            Assert.Single(sim.State.Tokens);
            Assert.Equal(LanPairing.PcTokenName, sim.State.Tokens[0].Name);
            minted = sim.State.Tokens[0].Token;
        }
        Assert.Equal(minted, connected.Token);
        Assert.Equal(minted, _pairing.Tokens.Get(connected.SerialNumber));
        Assert.Equal(minted, _pairing.Tokens.Find(null, connected.UsbMac));
        Assert.DoesNotContain(minted, File.ReadAllText(_settingsFile));

        var again = new LanConnectViewModel(_pairing, Base(sim), "Desk", storedToken: minted);
        await again.StartAsync();
        Assert.Equal(LanConnectState.Connected, again.State);
    }

    [Fact]
    public async Task Pair_over_usb_turns_on_key_mode_mints_a_token_and_reaches_the_bar()
    {
        var sim = await StartAsync("usb", "disabled");
        var usb = new BusyBarClient(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, Base(sim));
        DeviceEndpoint? paired = null;
        var flow = new LanPairFlowViewModel(_pairing, () => true, op => Wrap(op(usb, CancellationToken.None)), () => true,
            _ => Base(sim), ep => { paired = ep; return Task.CompletedTask; });

        await flow.StartCommand.ExecuteAsync(null);
        Assert.Equal(PairFlowState.NeedsKey, flow.State);
        Assert.True(AccessKeys.IsValidKey(flow.NewKey));

        flow.NewKey = "abc";
        Assert.False(flow.CanContinue);
        flow.NewKey = Key;
        await flow.ContinueCommand.ExecuteAsync(null);

        Assert.Equal(PairFlowState.Paired, flow.State);
        Assert.All(flow.Steps, s => Assert.Equal(PairStepState.Done, s.State));
        Assert.NotNull(paired);
        lock (sim.State.Sync)
        {
            Assert.Equal("key", sim.State.AccessMode);
            Assert.Equal(Key, sim.State.AccessKey);
            Assert.Single(sim.State.Tokens);
            sim.State.Transport = "wifi";
        }

        var overWifi = _pairing.CreateClient(Base(sim), _pairing.Tokens.Get(paired!.SerialNumber));
        var name = await overWifi.Name.GetAsync();
        Assert.False(string.IsNullOrEmpty(name));
        await Assert.ThrowsAsync<BusyBarForbiddenException>(() => _pairing.CreateClient(Base(sim), "nottherightkey").Name.GetAsync());

        lock (sim.State.Sync) sim.State.Transport = "usb";
        await flow.StartCommand.ExecuteAsync(null);
        Assert.Equal(PairFlowState.Paired, flow.State);
        lock (sim.State.Sync) Assert.Single(sim.State.Tokens);
    }

    [Fact]
    public async Task Pair_flow_without_usb_asks_for_the_cable()
    {
        var flow = new LanPairFlowViewModel(_pairing, () => false, _ => Task.FromResult<UsbPairResult?>(null), () => true);
        await flow.StartCommand.ExecuteAsync(null);
        Assert.Equal(PairFlowState.Failed, flow.State);
        Assert.Equal(LanStrings.PairNeedsUsb, flow.ResultText);
    }

    private static async Task<UsbPairResult?> Wrap(Task<UsbPairResult> t) => await t;

    [Fact]
    public async Task Generated_key_is_accepted_by_firmware_before_api_29()
    {
        var sim = await SimulatorHost.StartAsync(new SimulatorOptions
        {
            Urls = "http://127.0.0.1:0", Transport = "usb", AccessMode = "enabled", ApiVersion = "27.16.0",
        });
        await using var _ = sim;
        var usb = new BusyBarClient(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, Base(sim));
        var key = LanPairing.GenerateKey();

        Assert.Matches("^[0-9]{4,10}$", key);
        Assert.False(AccessKeys.IsValidKey("abcd1234"));
        Assert.False(AccessKeys.IsValidKey("12345678901"));
        await usb.Access.SetAsync(AccessMode.Key, key);
        lock (sim.State.Sync)
        {
            Assert.Equal("key", sim.State.AccessMode);
            Assert.Equal(key, sim.State.AccessKey);
        }
    }
}
