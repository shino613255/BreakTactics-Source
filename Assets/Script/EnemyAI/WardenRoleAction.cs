using System.Collections.Generic;

// 護符の巡礼者（Warden）の行動選択。HPが閾値以下なら回復の技（再生祈祷）→ 結界がなければ結界の技（護符障壁）
// → 防御アップが切れていればガード → そのほかの攻撃（魔札投げ）の優先順。スキルは ID ではなく、何をするスキルかで探す。
public class WardenRoleAction : IEnemyRoleAction
{
    private const float RenewalHpThreshold = 0.6f;

    public SkillData ChooseSkill(EnemyManager enemy, List<SkillData> pool, PlayerManager player)
    {
        SkillData renewal = pool.Find(s => s.HasSelfEffect(SelfEffectType.HealMaxHpRate));
        SkillData ward = pool.Find(s => s.HasSelfEffect(SelfEffectType.Ward));
        SkillData guard = !enemy.IsDefenseBuffed
            ? pool.Find(s => s.GrantsBuff(BuffType.DefenseUp))
            : null;
        SkillData basicAttack = pool.Find(s => SkillUseRules.IsDirectAttack(s));

        return (enemy.hp <= enemy.maxHp * RenewalHpThreshold ? renewal : null)
            ?? (!enemy.BattleEffects.HasWard ? ward : null)
            ?? guard
            ?? basicAttack;
    }
}
