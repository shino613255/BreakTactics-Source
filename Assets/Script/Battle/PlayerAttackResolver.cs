using UnityEngine;

// プレイヤーの攻撃1回分の計算（ダメージの組み立て・会心・命中・状態異常・カウンターの反射）。
// 画面の表示は行わない。実際の戦闘（BattleManager）とシミュレーター（BattleSimulator）の両方から使う。
public static class PlayerAttackResolver
{
    // 会心の判定前のダメージ。skill が null のときは通常攻撃。
    public static int CalculateBaseDamage(PlayerManager player, EnemyManager enemy, SkillData skill)
    {
        if (skill == null)
        {
            return DamageRule.CalcNormalAttack(player.at, enemy.def);
        }

        if (skill.skillType == SkillType.Magic)
        {
            return DamageRule.CalcMagic(player.mag, enemy.mdef, skill.power);
        }

        return DamageRule.CalcPhysical(player.at, enemy.def, skill.power);
    }

    // 通常攻撃の攻撃情報を作る（会心の判定を含む）。
    public static AttackContext CreateNormalAttack(PlayerManager player, EnemyManager enemy)
    {
        int normalDamage = CalculateBaseDamage(player, enemy, null);
        int finalDamage = DamageRule.RollCrit(normalDamage, player.critRate, player.critMultiplier);
        return new AttackContext
        {
            baseDamage = finalDamage,
            mainDamageRate = 1f,
            partDamageRate = 1f,
            sourceSkill = null,
            isCritical = finalDamage > normalDamage
        };
    }

    // スキル攻撃の攻撃情報を作る（会心の判定を含む）。
    public static AttackContext CreateSkillAttack(PlayerManager player, EnemyManager enemy, SkillData skill)
    {
        int skillDamage = CalculateBaseDamage(player, enemy, skill);
        int finalDamage = skillDamage;
        if (skill.canCrit)
        {
            finalDamage = DamageRule.RollCrit(skillDamage, Mathf.Clamp01(player.critRate + skill.critBonus), player.critMultiplier);
        }

        return new AttackContext
        {
            baseDamage = finalDamage,
            mainDamageRate = skill.mainDamageRate,
            partDamageRate = skill.partDamageRate,
            sourceSkill = skill,
            isCritical = finalDamage > skillDamage
        };
    }

    // 攻撃が当たるか。通常攻撃は baseAccuracy、スキルはスキルの命中率を使う。
    public static bool RollHit(AttackContext ctx, EnemyManager enemy, float baseAccuracy)
    {
        float accuracy = ctx.sourceSkill != null ? ctx.sourceSkill.accuracy : baseAccuracy;
        return DamageRule.RollHit(accuracy, enemy.evasionRate, ctx.accuracyBonus);
    }

    // スキルの状態異常（やけど・凍結）を、確率で敵にかける。
    public static void TryApplyStatusEffect(AttackContext ctx, EnemyManager enemy)
    {
        if (ctx.sourceSkill == null)
        {
            return;
        }

        StatusEffectData effect = ctx.sourceSkill.statusEffect;
        if (effect == null)
        {
            return;
        }

        if (enemy == null || !enemy.IsAlive)
        {
            return;
        }

        float chance = ctx.sourceSkill.applyChance;
        if (Random.value > chance)
        {
            return;
        }

        switch (effect.type)
        {
            case StatusEffectType.Burn:
                enemy.ApplyBurn(effect);
                break;
            case StatusEffectType.Frozen:
                enemy.ApplyFrozen(effect);
                break;
        }
    }

    // 敵のカウンターで、プレイヤーが受ける反射ダメージを与える。与えたダメージを返す。
    public static int ApplyCounterDamage(PlayerManager player, EnemyManager enemy, int hpBefore)
    {
        // 反射ダメージは実際に減った本体HPを基準とし、ガードの対象外とする。
        int reflectedDamage = enemy.GetCounterDamage(Mathf.Max(0, hpBefore - enemy.hp));
        if (reflectedDamage > 0)
        {
            player.TakeDamageRaw(reflectedDamage);
        }

        return reflectedDamage;
    }
}
