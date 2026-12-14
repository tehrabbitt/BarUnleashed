// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace BarUnleashed.Ble;

public static class BleAddress
{
    /// <summary>48 bit address as "AA:BB:CC:DD:EE:FF".</summary>
    public static string Format(ulong address)
    {
        Span<char> s = stackalloc char[17];
        for (var i = 0; i < 6; i++)
        {
            var b = (byte)(address >> (8 * (5 - i)));
            b.TryFormat(s[(i * 3)..], out _, "X2", CultureInfo.InvariantCulture);
            if (i < 5) s[i * 3 + 2] = ':';
        }
        return new string(s);
    }

    /// <summary>Accepts "AA:BB:CC:DD:EE:FF", "AA-BB-..." or 12 hex digits.</summary>
    public static bool TryParse(string? text, out ulong address)
    {
        address = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var hex = new string(text.Where(c => c is not (':' or '-' or ' ')).ToArray());
        return hex.Length == 12 && ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
    }

    public static string Compact(ulong address) => address.ToString("x12", CultureInfo.InvariantCulture);
}

public sealed record BleAdvertisement
{
    public required ulong Address { get; init; }
    public string? Name { get; init; }
    public IReadOnlyList<ushort> CompanyIds { get; init; } = [];
    public IReadOnlyList<Guid> ServiceUuids { get; init; } = [];
    public short Rssi { get; init; }
    public bool IsConnectable { get; init; } = true;
    public bool IsScanResponse { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    public string AddressText => BleAddress.Format(Address);

    /// <summary>Company id 0x0E29 is only advertised while the bar has no bond, that is in pairing mode.</summary>
    public bool IsPairingMode => CompanyIds.Contains(BleConstants.CompanyId);

    public bool AdvertisesBusyService => ServiceUuids.Contains(BleUuids.AdvertisedService);

    public bool LooksLikeBusyBar => IsPairingMode || AdvertisesBusyService;
}

/// <summary>Source of advertisements. ScanAsync runs until the token is cancelled; one scan at a time per instance.</summary>
public interface IBleScanner : IAsyncDisposable
{
    IAsyncEnumerable<BleAdvertisement> ScanAsync(CancellationToken cancellationToken);
}
