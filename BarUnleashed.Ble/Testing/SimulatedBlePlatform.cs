// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble.Testing;

/// <summary>IBlePlatform backed by FakeGattLink and FakeBleScanner, forwarding to a simulator URL. For the app's --sim mode.</summary>
public sealed class SimulatedBlePlatform : IBlePlatform
{
    public const ulong SimulatedAddress = 0x020000000003;

    private readonly Uri _simulatorUrl;
    private bool _paired;

    public SimulatedBlePlatform(Uri simulatorUrl, string name = "BUSY Bar SIM", int maxPduSize = BleConstants.MaxAttMtu)
    {
        _simulatorUrl = simulatorUrl ?? throw new ArgumentNullException(nameof(simulatorUrl));
        Name = name;
        MaxPduSize = maxPduSize;
    }

    public string Name { get; }

    public int MaxPduSize { get; }

    public bool IsSupported => true;

    public Task<BleAdapterState> GetAdapterStateAsync(CancellationToken cancellationToken = default) => Task.FromResult(BleAdapterState.Ready);

    public IBleScanner CreateScanner() => FakeBleScanner.ForSimulator(Name, SimulatedAddress);

    public IGattLink CreateLink(ulong address) => new FakeGattLink(new FakeGattLinkOptions
    {
        HttpTarget = _simulatorUrl,
        DeviceId = BleAddress.Format(address),
        Name = Name,
        MaxPduSize = MaxPduSize,
    });

    public Task<IReadOnlyList<PairedBar>> ListPairedBarsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PairedBar>>(_paired ? [new PairedBar("sim", SimulatedAddress, Name, true)] : []);

    public Task PairAsync(ulong address, bool? advertisedPairingMode = null, CancellationToken cancellationToken = default)
    {
        if (address != SimulatedAddress) throw new BleTransportException(BleErrorKind.Unreachable);
        _paired = true;
        return Task.CompletedTask;
    }

    public Task UnpairAsync(ulong address, CancellationToken cancellationToken = default)
    {
        _paired = false;
        return Task.CompletedTask;
    }
}
