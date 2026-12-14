// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Lan;

public enum PairStepState { Pending, Running, Done, Warning, Failed }

public sealed partial class PairStepViewModel(PairStep step, string title) : ObservableObject
{
    public PairStep Step { get; } = step;
    public int Number => (int)Step + 1;
    [ObservableProperty] public partial string Title { get; set; } = title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending), nameof(IsRunning), nameof(IsDone), nameof(IsWarning), nameof(IsFailed))]
    public partial PairStepState State { get; set; }

    public bool IsPending => State == PairStepState.Pending;
    public bool IsRunning => State == PairStepState.Running;
    public bool IsDone => State == PairStepState.Done;
    public bool IsWarning => State == PairStepState.Warning;
    public bool IsFailed => State == PairStepState.Failed;
}

public enum PairFlowState { Idle, NeedsKey, Running, Paired, PairedNotOnWifi, PairedNotReachable, Failed }

/// <summary>"Pair this PC" over USB: key mode, a token for this PC, stored protected, then a check over Wi-Fi.</summary>
public sealed partial class LanPairFlowViewModel : ObservableObject
{
    private readonly LanPairing _pairing;
    private readonly Func<bool> _onUsb;
    private readonly PairRunner _run;
    private readonly Func<bool> _tokensSupported;
    private readonly Func<WifiStatus, Uri?> _lanAddressOf;
    private readonly Func<DeviceEndpoint, Task>? _onPaired;

    /// <summary>Runs one device operation against the USB connection; null when it failed or there is no connection.</summary>
    public delegate Task<UsbPairResult?> PairRunner(Func<IBusyBarClient, CancellationToken, Task<UsbPairResult>> operation);

    public LanPairFlowViewModel(LanPairing pairing, Func<bool> onUsb, PairRunner run, Func<bool> tokensSupported,
        Func<WifiStatus, Uri?>? lanAddressOf = null, Func<DeviceEndpoint, Task>? onPaired = null)
    {
        _pairing = pairing;
        _onUsb = onUsb;
        _run = run;
        _tokensSupported = tokensSupported;
        _lanAddressOf = lanAddressOf ?? LanPairing.DefaultLanAddress;
        _onPaired = onPaired;
        Steps =
        [
            new PairStepViewModel(PairStep.Access, LanStrings.PairStepAccess),
            new PairStepViewModel(PairStep.Token, LanStrings.PairStepToken),
            new PairStepViewModel(PairStep.Reach, LanStrings.PairStepReach),
        ];
    }

    public ObservableCollection<PairStepViewModel> Steps { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(NeedsKey), nameof(ShowSteps), nameof(ShowResult), nameof(IsSuccess), nameof(IsProblem), nameof(ShowWifiAction))]
    public partial PairFlowState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyError), nameof(CanContinue))]
    public partial string NewKey { get; set; } = "";

    [ObservableProperty] public partial string ResultText { get; private set; } = "";
    [ObservableProperty] public partial DeviceEndpoint? LanEndpoint { get; private set; }
    [ObservableProperty] public partial bool TokenSaved { get; private set; }

    public bool IsRunning => State == PairFlowState.Running;
    public bool NeedsKey => State == PairFlowState.NeedsKey;
    public bool ShowSteps => State is not (PairFlowState.Idle or PairFlowState.NeedsKey);
    public bool ShowResult => State is PairFlowState.Paired or PairFlowState.PairedNotOnWifi or PairFlowState.PairedNotReachable or PairFlowState.Failed;
    public bool IsSuccess => State == PairFlowState.Paired;
    public bool IsProblem => State is PairFlowState.PairedNotOnWifi or PairFlowState.PairedNotReachable or PairFlowState.Failed;
    public bool ShowWifiAction => State == PairFlowState.PairedNotOnWifi;
    public string? KeyError => NewKey.Length == 0 || AccessKeys.IsValidKey(NewKey) ? null : LanStrings.AccessKeyInvalid;
    public bool CanContinue => AccessKeys.IsValidKey(NewKey) && !IsRunning;

    [RelayCommand]
    public Task Start() => RunAsync(null);

    [RelayCommand]
    private void Generate() => NewKey = LanPairing.GenerateKey();

    [RelayCommand]
    private Task Continue() => CanContinue ? RunAsync(NewKey) : Task.CompletedTask;

    [RelayCommand]
    private void Reset()
    {
        foreach (var s in Steps) s.State = PairStepState.Pending;
        State = PairFlowState.Idle;
        ResultText = "";
    }

    private async Task RunAsync(string? key)
    {
        if (!_onUsb())
        {
            ResultText = LanStrings.PairNeedsUsb;
            State = PairFlowState.Failed;
            return;
        }
        foreach (var s in Steps)
        {
            s.State = PairStepState.Pending;
            s.Title = Title(s.Step, false);
        }
        State = PairFlowState.Running;
        PairStep? current = null;
        var progress = new SyncProgress(step =>
        {
            if (current is { } prev) Step(prev).State = PairStepState.Done;
            if (current is { } p) Step(p).Title = Title(p, true);
            current = step;
            Step(step).State = PairStepState.Running;
        });

        var r = await _run((usb, ct) => _pairing.PairOverUsbAsync(usb, _tokensSupported(), key, _lanAddressOf, progress, ct))
            ?? new UsbPairResult(UsbPairOutcome.Failed, Detail: LanStrings.PairLost);
        TokenSaved = r.TokenSaved;
        switch (r.Outcome)
        {
            case UsbPairOutcome.NeedsKey:
                foreach (var s in Steps) s.State = PairStepState.Pending;
                if (NewKey.Length == 0) NewKey = LanPairing.GenerateKey();
                State = PairFlowState.NeedsKey;
                return;
            case UsbPairOutcome.Paired:
                MarkThroughToken();
                Step(PairStep.Reach).State = PairStepState.Done;
                Step(PairStep.Reach).Title = string.Format(CultureInfo.CurrentCulture, LanStrings.PairStepReachDone, r.LanAddress?.Authority);
                LanEndpoint = r.LanEndpoint;
                ResultText = LanStrings.PairDone;
                NewKey = "";
                State = PairFlowState.Paired;
                if (_onPaired is not null && r.LanEndpoint is not null) await _onPaired(r.LanEndpoint);
                break;
            case UsbPairOutcome.NotOnWifi:
                MarkThroughToken();
                Step(PairStep.Reach).State = PairStepState.Warning;
                ResultText = LanStrings.PairNotOnWifi;
                NewKey = "";
                State = PairFlowState.PairedNotOnWifi;
                break;
            case UsbPairOutcome.NotReachable:
                MarkThroughToken();
                Step(PairStep.Reach).State = PairStepState.Warning;
                ResultText = string.Format(CultureInfo.CurrentCulture, LanStrings.PairNotReachable, r.LanAddress?.Authority);
                NewKey = "";
                State = PairFlowState.PairedNotReachable;
                break;
            default:
                if (current is { } c) Step(c).State = PairStepState.Failed;
                ResultText = string.Format(CultureInfo.CurrentCulture, LanStrings.PairFailed, r.Detail);
                State = PairFlowState.Failed;
                break;
        }
    }

    private void MarkThroughToken()
    {
        Step(PairStep.Access).State = PairStepState.Done;
        Step(PairStep.Access).Title = Title(PairStep.Access, true);
        Step(PairStep.Token).State = PairStepState.Done;
        Step(PairStep.Token).Title = Title(PairStep.Token, true);
    }

    private string Title(PairStep step, bool done) => step switch
    {
        PairStep.Access => done ? LanStrings.PairStepAccessDone : LanStrings.PairStepAccess,
        PairStep.Token => done ? (TokenSaved || _pairing.Tokens.CanPersist ? LanStrings.PairStepTokenDone : LanStrings.PairStepTokenMemory) : LanStrings.PairStepToken,
        _ => LanStrings.PairStepReach,
    };

    private PairStepViewModel Step(PairStep s) => Steps[(int)s];

    private sealed class SyncProgress(Action<PairStep> report) : IProgress<PairStep>
    {
        public void Report(PairStep value) => report(value);
    }
}
