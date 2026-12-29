// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Goobstation.Server.Zombies.Smart;

/// <summary>
/// Бесконечная задача HTN. Всё поведение живёт в <see cref="SmartZombieSystem"/>,
/// а HTN отвечает только за сон и пробуждение NPC (смерть, вселение игрока и т.п.).
/// </summary>
public sealed partial class ZombieBrainOperator : HTNOperator
{
    private SmartZombieSystem _brain = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _brain = sysManager.GetEntitySystem<SmartZombieSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        _brain.Halt(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}
