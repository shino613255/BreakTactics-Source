using System.Collections;
using System.Collections.Generic;

public class TankBossRoleAction : IEnemyRoleAction
{
    private readonly TankRoleAction tankRoleAction
        = new TankRoleAction();

    private bool bossGimmickUsed = false;
    private bool poisonTacticUnlocked = false;
    private bool heavyAttackUnlocked = false;
    private bool heavyAttackDeferred = false;
    private SkillData pendingHeavyAttack;
    private EnemyManager pendingHeavyAttackEnemy;

    public SkillData PendingHeavyAttack => pendingHeavyAttack;

    public SkillData ChooseSkill(
        EnemyManager enemy,
        List<SkillData> pool,
        PlayerManager player
    )
    {
        return ChooseSkill(enemy, pool, player, false);
    }

    public SkillData ChooseSkill(
        EnemyManager enemy,
        List<SkillData> pool,
        PlayerManager player,
        bool allowHeavyAttackStance = false
    )
    {
        float hpRate =
            (float)enemy.hp / enemy.maxHp;

        if (hpRate <= 0.75f)
            poisonTacticUnlocked = true;

        if (hpRate <= 0.35f)
            heavyAttackUnlocked = true;

        SkillData heavyAttack = pool.Find(skill =>
            skill == enemy.data.AnnouncementSkillName &&
            skill.skillType == SkillType.Physical);
        // 重撃は必ず構えを経由させるため、通常の候補から除外する。
        pool = pool.FindAll(skill => skill != enemy.data.AnnouncementSkillName);

        if (allowHeavyAttackStance && pendingHeavyAttack != null)
            return null;

        SkillData poisonSkill =
            player != null && player.IsAlive && !player.IsPoisoned
                ? pool.Find(s => s.statusEffect != null &&
                    s.statusEffect.type == StatusEffectType.Poison)
                : null;

        // HP半分以下の専用行動は、使用可能な候補が見つかった時点で使用済みとする。
        if (
            hpRate <= 0.5f &&
            !bossGimmickUsed
        )
        {
            if (poisonSkill != null)
            {
                bossGimmickUsed = true;

                return poisonSkill;
            }
            SkillData healSkill =
                pool.Find(
                    s => s.skillType == SkillType.Heal
                );

            if (healSkill != null)
            {
                bossGimmickUsed = true;
                return healSkill;
            }

            SkillData defenseSkill =
                pool.Find(s => s.GrantsBuff(BuffType.DefenseUp));

            if (defenseSkill != null && !enemy.IsDefenseBuffed)
            {
                bossGimmickUsed = true;
                return defenseSkill;
            }

            SkillData magicDefenseSkill =
                pool.Find(s => s.GrantsBuff(BuffType.MagicDefenseUp));

            if (
                magicDefenseSkill != null &&
                !enemy.IsMagicDefenseBuffed
            )
            {
                bossGimmickUsed = true;
                return magicDefenseSkill;
            }
        }

        SkillData tankSkill = tankRoleAction.ChooseSkill(
            enemy,
            pool,
            false
        );
        SkillData fallbackSkill = tankSkill != null
            ? tankSkill
            : poisonTacticUnlocked ? poisonSkill : null;
        if (fallbackSkill == null)
            fallbackSkill = TankRoleAction.ChooseCounterSkill(enemy, pool);

        if (allowHeavyAttackStance && heavyAttackUnlocked && heavyAttack != null &&
            enemy.IsAlive && player != null && player.IsAlive)
        {
            // 重撃の構えを後回しにできるのは1回のみ。
            if (fallbackSkill != null && !heavyAttackDeferred)
            {
                heavyAttackDeferred = true;
                return fallbackSkill;
            }

            pendingHeavyAttack = heavyAttack;
            pendingHeavyAttackEnemy = enemy;
            heavyAttackDeferred = false;
            return null;
        }

        return fallbackSkill;
    }

    public SkillData TakePendingHeavyAttack(EnemyManager enemy)
    {
        SkillData skill = enemy != null && pendingHeavyAttackEnemy == enemy ? pendingHeavyAttack : null;
        pendingHeavyAttack = null;
        pendingHeavyAttackEnemy = null;
        return skill;
    }

    public void ResetState()
    {
        bossGimmickUsed = false;
        poisonTacticUnlocked = false;
        heavyAttackUnlocked = false;
        heavyAttackDeferred = false;
        pendingHeavyAttack = null;
        pendingHeavyAttackEnemy = null;
    }
}
