using UnityEngine;

// 戦闘中に表示するメッセージの文章をまとめたクラス。
// 文章を変えたいときは、ここだけを直せばよい。
public static class BattleMessages
{
    // ---- プレイヤーの行動 ----

    public const string ChoosePart = "攻撃する部位を選択！";
    public const string CannotAttackPartWithSkill = "このスキルでは部位を攻撃できませんわ。";

    public static string ChoosePartForSkill(SkillData skill)
    {
        return $"{skill.skillName}：部位を選択！";
    }

    public static string PlayerMiss(string playerName, string enemyName)
    {
        return $"{playerName}の攻撃！\nしかし{enemyName}に当たらなかった！";
    }

    // 部位への攻撃結果（会心・弱点・ダメージ・部位HP）。
    public static string Attack(BodyPart part, AttackContext ctx, EnemyPartsController.AttackResult result)
    {
        string message = ctx.isCritical ? "クリティカル！\n" : string.Empty;

        if (ctx.sourceSkill != null)
        {
            message += $"{ctx.sourceSkill.skillName}で{part.GetPartNameJP()}に攻撃！";
        }
        else
        {
            message += $"{part.GetPartNameJP()}を攻撃！";
        }

        if (result.damageMultiplier > 1f)
        {
            message += "\n弱点！";
        }
        else if (result.damageMultiplier > 0f && result.damageMultiplier < 1f)
        {
            message += "\n耐性あり";
        }

        message += $"\nダメージ：本体{result.mainDamage}／部位{result.partDamage}";
        // 破壊可能な部位は、攻撃後の部位HPと最大値も表示する。
        if (part.canBreak)
        {
            message += $"\n部位HP：{part.CurrentPartHp}／{part.maxPartHp}";
        }

        return message;
    }

    // 部位を壊したときの効果。何もなければ空文字。
    public static string PartBreak(
        BodyPart part,
        bool wasBroken,
        bool justBroken,
        int defenseDown,
        int magicDefenseDown,
        float accuracyDown)
    {
        if (justBroken)
        {
            switch (part.partType)
            {
                case PartType.Face:
                    return $"顔を破壊！\n防御-{defenseDown}／魔法防御-{magicDefenseDown}";
                case PartType.Hand:
                    return $"手を破壊！\n通常攻撃の命中率-{Mathf.RoundToInt(accuracyDown * 100f)}ポイント";
                case PartType.Leg:
                    return "脚を破壊！\nこのターンからプレイヤーは2回行動！";
            }
        }

        return wasBroken ? "この部位は破壊済み。\n再攻撃では妨害できない。" : string.Empty;
    }

    // 手の破壊で、予告・構え中の技を中断したとき。
    public static string InterruptedByHandBreak(SkillData skill, bool isBossHeavyAttack)
    {
        return isBossHeavyAttack
            ? $"{skill.skillName}を中断した！\n敵はこのターン行動しない。"
            : $"妨害成功！{skill.skillName}を中断！\n敵はこのターン行動しない。";
    }

    public static string TechniqueLearned(BodyPart part)
    {
        return $"戦技習得！ {part.GetPartNameJP()}の戦技を得た！";
    }

    public static string SkillSealed(SkillData skill)
    {
        return $"{skill.skillName}を封印！\n敵は以後このスキルを使えない。";
    }

    public static string Counter(int reflectedDamage)
    {
        return $"カウンター！\nプレイヤーは{reflectedDamage}ダメージ受けた！";
    }

    public static string PoisonDamage(int damage)
    {
        return $"毒ダメージ！\n{damage}ダメージ受けた！";
    }

    public const string PoisonCured = "毒が自然に解除された！";

    // ---- 敵の予告 ----

    // プレイヤーのターンの最初に出す、次の敵の行動の予告。
    public static string EnemyTelegraph(EnemyManager enemy, EnemyActionPlanner planner)
    {
        if (!planner.HasPlannedTelegraph())
        {
            return string.Empty;
        }

        bool isBossHeavyAttack = EnemyActionPlanner.UsesBossHeavyAttack(enemy);
        string skillName = planner.PlannedSkill.skillName;
        string announcementName = isBossHeavyAttack ? skillName + "！" : skillName;
        if (planner.IsInterrupted)
        {
            return $"{skillName}は中断済み！\n敵はこのターン行動しない。";
        }

        string announcement = isBossHeavyAttack && planner.RemainingChargeTurns > 1
            ? $"{enemy.name}は{skillName}を構えている！\nあと{planner.RemainingChargeTurns - 1}回構えてから発動！"
            : $"次の敵行動：{announcementName}";

        // 壊れていない手が残っていれば、妨害の方法を知らせる。
        bool hasHands = false;
        foreach (BodyPart part in enemy.GetComponentsInChildren<BodyPart>(true))
        {
            if (part.partType != PartType.Hand || !part.canBreak)
            {
                continue;
            }

            hasHands = true;
            if (!part.IsBroken)
            {
                return $"{announcement}\n壊れていない手を破壊すると中断！";
            }
        }

        return $"{announcement}\n" + (hasHands ? "両手は破壊済み。今回は妨害不可。" : "破壊できる手がなく、今回は妨害不可。");
    }

    // ---- 敵の行動 ----

    public static string BurnDamage(int damage)
    {
        return $"火傷ダメージ！\n敵は{damage}ダメージ受けた";
    }

    public static string EnemyKeepsCharging(string enemyName)
    {
        return $"{enemyName}は強力な一撃の構えを続けている！";
    }

    public static string EnemyStartedCharge(string enemyName)
    {
        return $"{enemyName}は強力な一撃を構えた！";
    }

    public static string EnemyActionInterrupted(SkillData skill, string enemyName)
    {
        return $"{skill.skillName}は中断された！\n{enemyName}は行動できない！";
    }

    public const string EnemyMiss = "敵の攻撃！\nしかし外れた！";

    public static string EnemyNormalAttack(int damage)
    {
        return $"敵の攻撃！\nプレイヤーは{damage}ダメージ受けた";
    }

    // ---- 戦闘の終わり ----

    public static string BattleEnd(BattleResult result, string enemyName)
    {
        return result == BattleResult.Victory
            ? $"{enemyName}を倒した"
            : "プレイヤーは倒れた。";
    }
}
