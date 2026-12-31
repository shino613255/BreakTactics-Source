using UnityEngine;

public static class SkillUseRules
{
    public static bool IsDirectAttack(SkillData skill) => skill != null &&
        (skill.skillType == SkillType.Physical || skill.skillType == SkillType.Magic);

    public static int HpCost(UnitBase user, SkillData skill)
    {
        float rate = skill.hpCostRate;
        return rate > 0f ? Mathf.Max(1, Mathf.CeilToInt(user.maxHp * rate)) : 0;
    }

    public static int MpCost(UnitBase user, SkillData skill) => user is PlayerManager player
        ? player.GetSkillMpCost(skill)
        : Mathf.Max(0, skill.mpCost);

    public static bool CanUse(UnitBase user, UnitBase target, SkillData skill, out string reason)
    {
        reason = "スキルを使用できない。";
        if (user == null || target == null || skill == null || !user.IsAlive || !target.IsAlive)
        {
            return false;
        }

        if (skill.targetType == TargetType.Self ? target != user : target == user)
        {
            return false;
        }

        // 編成時に Class Skills と Common Skills への登録を検証済み。
        if (user is PlayerManager player && !player.HasSkill(skill))
        {
            reason = "この職業では使用できないスキル。";
            return false;
        }

        // プレイヤー専用のスキルは、スキルデータの playerOnly で判定する。
        if (user is EnemyManager && skill.playerOnly)
        {
            return false;
        }

        if (user is EnemyManager enemy && EnemySkillSeal.IsSealed(enemy, skill))
        {
            return false;
        }

        var cooldowns = user.GetComponent<SkillCooldowns>();
        if (cooldowns != null && !cooldowns.IsReady(skill))
        {
            reason = $"{skill.skillName}はクールダウン中！";
            return false;
        }

        if (user.mp < MpCost(user, skill))
        {
            reason = "MPが足りない！";
            return false;
        }

        if (user.hp <= HpCost(user, skill))
        {
            reason = "HPコストを支払うと倒れてしまう！";
            return false;
        }

        if (!MeetsUseCondition(user, skill.useCondition, ref reason))
        {
            return false;
        }

        reason = string.Empty;
        return true;
    }

    // スキルデータの「使える条件」を満たしているか。満たさないときは理由を reason に入れる。
    private static bool MeetsUseCondition(UnitBase user, SkillUseCondition condition, ref string reason)
    {
        switch (condition)
        {
            case SkillUseCondition.RequiresPoison:
                if (user is not PlayerManager poisoned || !poisoned.IsPoisoned)
                {
                    reason = "毒状態ではない。";
                    return false;
                }
                return true;

            case SkillUseCondition.RequiresHpNotFull:
                if (user.hp >= user.maxHp)
                {
                    reason = "HPは満タン。";
                    return false;
                }
                return true;

            case SkillUseCondition.RequiresNoEmpoweredAttack:
                return !HasEmpoweredAttacks(user);

            case SkillUseCondition.RequiresNoWard:
                return user is not EnemyManager warded || !warded.BattleEffects.HasWard;

            default:
                return true;
        }
    }

    private static bool HasEmpoweredAttacks(UnitBase user)
    {
        if (user is EnemyManager enemy)
        {
            return enemy.BattleEffects.EmpoweredAttacks > 0;
        }

        if (user is PlayerManager player)
        {
            return player.BattleEffects.EmpoweredAttacks > 0;
        }

        return false;
    }

    public static bool TryPay(UnitBase user, UnitBase target, SkillData skill, out string reason)
    {
        if (!CanUse(user, target, skill, out reason))
        {
            return false;
        }

        user.mp -= MpCost(user, skill);
        user.hp -= HpCost(user, skill);
        return true;
    }
}
