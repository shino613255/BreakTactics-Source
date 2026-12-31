using System.Collections.Generic;

// 魔導監察官（Caster）の行動選択。プレイヤーにMPがあればMPを奪う技（魔力徴収）→ 予告技（禁呪光槍）
// → 防御アップが切れていればガード → そのほかの魔法攻撃（魔弾）の優先順。
// スキルは ID ではなく、何をするスキルかで探す。
public class CasterRoleAction : IEnemyRoleAction
{
    public SkillData ChooseSkill(EnemyManager enemy, List<SkillData> pool, PlayerManager player)
    {
        SkillData announced = enemy.data != null ? enemy.data.AnnouncementSkillName : null;

        SkillData manaDrain = pool.Find(s => s.mpDrain > 0);
        SkillData chargedAttack = pool.Find(s => s == announced);
        SkillData guard = !enemy.IsDefenseBuffed
            ? pool.Find(s => s.GrantsBuff(BuffType.DefenseUp))
            : null;
        SkillData basicMagic = pool.Find(s => s.skillType == SkillType.Magic && s.mpDrain == 0 && s != announced);

        return (player != null && player.mp > 0 ? manaDrain : null)
            ?? chargedAttack
            ?? guard
            ?? basicMagic;
    }
}
