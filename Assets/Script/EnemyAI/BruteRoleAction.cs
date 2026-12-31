using System.Collections.Generic;

// 格闘家（Brute）の行動選択。予告技（破山斧）→ 物理強化の技（血気。強化が残っておらず、HPが足りる場合）
// → そのほかの物理攻撃（砕き割り）の優先順。スキルは ID ではなく、何をするスキルかで探す。
public class BruteRoleAction : IEnemyRoleAction
{
    public SkillData ChooseSkill(EnemyManager enemy, List<SkillData> pool, PlayerManager player)
    {
        SkillData announced = enemy.data != null ? enemy.data.AnnouncementSkillName : null;

        SkillData chargedAttack = pool.Find(s => s == announced);
        SkillData empower = pool.Find(s => s.HasSelfEffect(SelfEffectType.EmpowerPhysical));
        SkillData basicAttack = pool.Find(s => s.skillType == SkillType.Physical && s != announced);

        // HP消費量は、実際の支払いと同じく SkillUseRules.HpCost で求める。
        bool canEmpower = empower != null &&
            enemy.BattleEffects.EmpoweredAttacks == 0 &&
            enemy.hp > SkillUseRules.HpCost(enemy, empower);

        return chargedAttack
            ?? (canEmpower ? empower : null)
            ?? basicAttack;
    }
}
