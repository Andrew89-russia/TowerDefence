using System;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace TowerDefence;

// Uses a vanilla action/node; no replacement of the bot's brain or mover.
public sealed class TDAssaultLayer : BaseLogicLayer
{
    private const float ArrivalRadius = 5f;
    private const float ResumeRadius = 9f;
    private readonly Vector3 rawTarget;
    private readonly BotLogicDecision moveDecision;
    private readonly NavMeshPath path = new NavMeshPath();
    private Vector3 target;
    private bool targetReady;
    private bool arrived;
    private bool wasSelected;
    private float nextPathCheck;
    private float nextPathErrorLog;
    private float nextDecisionLog;
    private bool disabled;

    public TDAssaultLayer(BotOwner owner, int priority, Vector3 destination,
        BotLogicDecision decision) : base(owner, priority)
    {
        rawTarget = destination;
        moveDecision = decision;
    }

    public override string Name() => "TD_Assault";

    private string Label => _owner.GetPlayer != null ? _owner.GetPlayer.ProfileId : "unknown";

    private bool CanAdvance()
    {
        return !disabled && EnemyBehaviourManager.Owns(_owner) && !_owner.IsDead &&
            _owner.BotState == EBotState.Active && _owner.Memory != null &&
            _owner.GoToSomePointData != null && _owner.Mover != null &&
            !_owner.Memory.HaveEnemy && _owner.Memory.GoalEnemy == null &&
            _owner.Medecine != null && !_owner.Medecine.Using &&
            !_owner.Medecine.FirstAid.Have2Do && _owner.WeaponManager != null &&
            !_owner.WeaponManager.Reload.Reloading;
    }

    private static float HorizontalSqr(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, z = a.z - b.z;
        return x * x + z * z;
    }

    private bool NearTarget(float radius) => targetReady &&
        HorizontalSqr(_owner.Position, target) <= radius * radius &&
        Mathf.Abs(_owner.Position.y - target.y) <= 3f;

    private bool EnsurePath()
    {
        if (Time.time < nextPathCheck) return targetReady;
        nextPathCheck = Time.time + 4f;
        targetReady = false;
        // Only a nearby NavMesh point is accepted, not a random distant location.
        if (NavMesh.SamplePosition(rawTarget, out var end, 3f, -1) &&
            NavMesh.SamplePosition(_owner.Position, out var start, 2f, -1) &&
            NavMesh.CalculatePath(start.position, end.position, -1, path) &&
            path.status == NavMeshPathStatus.PathComplete)
        {
            target = end.position;
            targetReady = true;
            return true;
        }
        if (Time.time >= nextPathErrorLog)
        {
            nextPathErrorLog = Time.time + 15f;
            EnemyBehaviourManager.Log("NO_PATH: " + Label + "; from=" + _owner.Position.ToString("F3") +
                "; target=" + rawTarget.ToString("F3"));
        }
        return false;
    }

    public override bool ShallUseNow()
    {
        try
        {
            if (!CanAdvance()) return false;
            if (!EnsurePath()) return false;
            if (arrived)
            {
                if (NearTarget(ResumeRadius)) return false;
                arrived = false;
            }
            if (NearTarget(ArrivalRadius))
            {
                arrived = true;
                TowerDefencePlugin.Trace("[TD AI] ARRIVED: " + Label + "; position=" + _owner.Position.ToString("F3"));
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            disabled = true;
            EnemyBehaviourManager.Log("LAYER_DISABLED: " + Label + "; " + ex);
            return false;
        }
    }

    public override AICoreActionResult<BotLogicDecision, CoreActionResultParams> GetDecision()
    {
        try
        {
            if (CanAdvance() && targetReady)
            {
                _owner.GoToSomePointData.SetPoint(target);
                if (Time.time >= nextDecisionLog)
                {
                    nextDecisionLog = Time.time + 10f;
                    TowerDefencePlugin.Trace("[TD AI] ADVANCE: " + Label + "; target=" + target.ToString("F3") +
                        "; distance=" + Vector3.Distance(_owner.Position, target).ToString("F1"));
                }
                return new AICoreActionResult<BotLogicDecision, CoreActionResultParams>(
                    moveDecision, "TD advance");
            }
        }
        catch (Exception ex)
        {
            disabled = true;
            EnemyBehaviourManager.Log("DECISION_ERROR: " + Label + "; " + ex);
        }
        return new AICoreActionResult<BotLogicDecision, CoreActionResultParams>(
            BotLogicDecision.holdPosition, "TD yield");
    }

    // Vanilla BaseLogicLayer.EndGoToPoint terminates if GoalEnemy is null.
    // Here the absence of an enemy is the normal condition for movement.
    public override AICoreActionEnd EndGoToPoint()
    {
        if (!ShallUseNow()) return new AICoreActionEnd("TD yield or arrived", true);
        if (_owner.GoToSomePointData.IsCome())
        {
            // Refresh decision/path if the vanilla node stops before our arrival radius.
            nextPathCheck = 0f;
            return new AICoreActionEnd("TD path reached", true);
        }
        return ContinueNodeLogic;
    }

    public override AICoreActionEnd EndHoldPosition() => new AICoreActionEnd("TD yield", true);

    internal void ObserveLayer(AICoreLayer<BotLogicDecision> layer)
    {
        bool selected = ReferenceEquals(layer, this);
        if (selected == wasSelected) return;
        wasSelected = selected;
        TowerDefencePlugin.Trace("[TD AI] " + (selected ? "LAYER_ENTER: " : "LAYER_YIELD: ") + Label +
            "; next=" + layer.Name());
        if (selected) nextPathCheck = 0f;
        // No Stop(), no combat memory edits, no forced movement during other layers.
    }
}
