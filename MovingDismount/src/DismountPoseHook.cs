using System;
using TaleWorlds.Engine;

namespace MovingDismount;

/// <summary>
/// Sits on the entity of the <see cref="RiderStandIn"/>, never on the player. The engine calls it right after it has worked out the rider's animation and before
/// the body, head and armour are drawn from it, which is the one moment a pose can be replaced for all of them.
/// The engine creates it by its class name, so the name has to be unique among all mods.
/// </summary>
public sealed class MovingDismountPoseHook : ScriptComponentBehavior
{
    internal Func<AnimResult, bool>? Pose;

    protected override bool SkeletonPostIntegrateCallback(AnimResult animResult)
    {
        Func<AnimResult, bool>? pose = Pose;
        if (pose == null)
        {
            return false;
        }

        try
        {
            return pose(animResult);
        }
        catch (Exception ex)
        {
            // An exception must never cross back into the engine.
            Pose = null;
            DismountLog.Error("pose", ex);
            return false;
        }
    }
}
