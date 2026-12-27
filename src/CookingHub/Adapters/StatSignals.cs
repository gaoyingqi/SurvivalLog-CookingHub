using ExiledToolkit.Game;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;

namespace CookingHub.Adapters;

/// <summary>
/// What tells the cooking screen a need changed. AttributeComponent.SyncAttr2UI (0x3217620) redraws one of the player's
/// bars, and the game's setters call it after every change. It has no relative jump or call in its first 14 bytes. The
/// hook only sets a flag the session reads on its
/// next half-second tick. Static because Harmony patches are; main thread only.
/// </summary>
internal static class StatSignals
{
    private static bool _isChanged;

    /// <summary>False when the hook could not go in; the needs are then read with every kitchen read instead.</summary>
    public static bool IsWatching { get; private set; }

    public static void Apply(PatchKit hooks)
    {
        IsWatching = hooks.Patch(typeof(StatSignals), typeof(AttributeComponent), nameof(AttributeComponent.SyncAttr2UI), new[] { typeof(AttrName) },
            postfix: nameof(AfterSync), consequence: "the needs on the cooking screen update only when the pot or the stove changes");
    }

    public static bool TakeChanged()
    {
        var isChanged = _isChanged;

        _isChanged = false;

        return isChanged;
    }

    private static void AfterSync() => _isChanged = true;
}
