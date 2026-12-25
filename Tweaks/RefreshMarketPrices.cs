using System;
using System.Threading;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;
using SimpleTweaksPlugin.Events;
using SimpleTweaksPlugin.TweakSystem;
using SimpleTweaksPlugin.Utility;

namespace SimpleTweaksPlugin.Tweaks;

[TweakName("Refresh Market Prices")]
[TweakDescription("Retries to get prices upon receiving the 'Please wait and try your search again' message")]
[TweakVersion(2)]
[TweakAuthor("Chalkos")]
public unsafe class RefreshMarketPrices : Tweak {
    [TweakHook(typeof(InfoProxyItemSearch), nameof(InfoProxyItemSearch.ProcessRequestResult), nameof(HandlePricesDetour))]
    private HookWrapper<InfoProxyItemSearch.Delegates.ProcessRequestResult>? processRequestResultHook = null;

    // Keep the native message intact. Only retry a throttled request for the same item.
    private const int RateLimited = 0x70000003;
    private const uint WaitMessage = 1998;
    private CancellationTokenSource? pending;
    private uint lastItem;
    private int consecutiveFailures;

    private void HandlePricesDetour(InfoProxyItemSearch* search, byte resultCount, int errorCode) {
        if (processRequestResultHook is not { } hook) return;
        hook.Original(search, resultCount, errorCode);
        try {
            CancelPending();
            if (Unloading || !Enabled || search == null || resultCount != 0 || errorCode == 0 || search->SearchItemId == 0) {
                ResetBackoff();
                return;
            }

            var item = search->SearchItemId;
            var request = search->CurrentRequestId;
            var nextRequest = search->NextRequestId;
            var waiting = search->WaitingForListings;
            if (item != lastItem) ResetBackoff();
            var delay = TimeSpan.FromSeconds(1.5 + 0.5 * consecutiveFailures);
            pending = new CancellationTokenSource();
            var token = pending.Token;
            Service.Framework.RunOnTick(() => Retry(item, request, nextRequest, waiting, errorCode, token), delay, 0, token);
        } catch (Exception ex) {
            ResetSearch();
            SimpleLog.Error(ex);
        }
    }

    private void Retry(uint item, byte request, byte nextRequest, bool wasWaiting, int errorCode, CancellationToken token) {
        if (token.IsCancellationRequested || pending == null || pending.Token != token || Unloading || !Enabled) return;
        pending.Dispose();
        pending = null;
        try {
            var search = InfoProxyItemSearch.Instance();
            var agent = AgentItemSearch.Instance();
            if (search == null || search->SearchItemId != item || search->CurrentRequestId != request ||
                search->NextRequestId != nextRequest || (!wasWaiting && search->WaitingForListings) ||
                agent == null || agent->ResultItemId != item || !ShowingThrottle(errorCode)) {
                ResetBackoff();
                return;
            }

            lastItem = item;
            consecutiveFailures++;
            Common.SendEvent(AgentId.ItemSearch, 2, 0, 0);
        } catch (Exception ex) {
            ResetBackoff();
            SimpleLog.Error(ex);
        }
    }

    private static bool ShowingThrottle(int errorCode) {
        var addon = Common.GetUnitBase<AddonItemSearchResult>("ItemSearchResult");
        if (addon == null || !addon->IsReady || !addon->IsVisible || addon->ErrorMessage == null ||
            !addon->ErrorMessage->AtkResNode.IsVisible() || addon->HitsMessage == null ||
            addon->HitsMessage->AtkResNode.IsVisible()) return false;
        if (errorCode == RateLimited) return true;

        // For other nonzero codes, require the exact localised retry message.
        return Service.Data.GetExcelSheet<Addon>().TryGetRow(WaitMessage, out var row)
            && row.Text.ExtractText() is { Length: > 0 } message
            && addon->ErrorMessage->NodeText.AsReadOnlySeStringSpan().ExtractText() == message;
    }

    private void CancelPending() {
        var source = pending;
        pending = null;
        source?.Cancel();
        source?.Dispose();
    }

    private void ResetBackoff() {
        consecutiveFailures = 0;
        lastItem = 0;
    }

    [AddonFinalize("ItemSearchResult")]
    private void ResetSearch() {
        CancelPending();
        ResetBackoff();
    }

    protected override void Disable() {
        ResetSearch();
        base.Disable();
    }

    public override void Dispose() {
        ResetSearch();
        base.Dispose();
    }
}
