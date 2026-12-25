using Content.Shared.ActionBlocker;

namespace Content.Shared.Containers;

public sealed partial class ExitContainerOnMoveSystem
{
    [Dependency] ActionBlockerSystem _actionBlocker = default!;

    private bool CanExit(EntityUid uid)
    {
        return _actionBlocker.CanMove(uid);
    }
}
