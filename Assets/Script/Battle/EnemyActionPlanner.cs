// 敵の「予告」と「構え」を管理する。
// ・予告：次の敵の行動を、プレイヤーのターンの最初に知らせる（Attacker の SameTurn）。
// ・構え：力をためてから大技を出す（Attacker の ChargeOnce、Caster・Brute、王の重撃）。
// 予告・構え中の技は、手を破壊すると中断できる。
// 実際の戦闘（BattleManager）とシミュレーター（BattleSimulator）の両方から使う。
public sealed class EnemyActionPlanner
{
    // 王の重撃は2回構えてから発動する。
    public const int BossHeavyChargeTurns = 2;
    // 王以外の構え技は1回構えてから発動する。
    public const int SingleTurnCharge = 1;

    private struct Plan
    {
        public EnemyManager enemy;
        public SkillData skill;
        public bool isReady;
        public bool isInterrupted;
        public bool isTelegraphed;
        public int remainingChargeTurns;
    }

    private readonly EnemyAI enemyAI;
    private EnemyManager enemy;
    private Plan plan;

    public EnemyActionPlanner(EnemyAI enemyAI)
    {
        this.enemyAI = enemyAI;
    }

    // 予定している技（予定がなければ null）。
    public SkillData PlannedSkill => plan.skill;
    // 手の破壊で中断済みか。
    public bool IsInterrupted => plan.isInterrupted;
    // このターンの予告をプレイヤーに表示済みか。
    public bool IsTelegraphed => plan.isTelegraphed;
    // 発動までに残っている構えの回数。
    public int RemainingChargeTurns => plan.remainingChargeTurns;

    // ---- 敵データから分かる、予告・構えの種類 ----

    // 予告したターンに発動する敵（Attacker の SameTurn）。
    public static bool UsesSameTurnAnnouncement(EnemyManager target)
    {
        return target != null && target.data != null && target.data.UsesSameTurnAnnouncement;
    }

    // 2回構えてから重撃を出す王。
    public static bool UsesBossHeavyAttack(EnemyManager target)
    {
        return target != null &&
            target.data != null &&
            target.data.UsesHeavyAttackTactics &&
            target.data.AnnouncementSkillName != null &&
            target.data.AnnouncementSkillName.skillType == SkillType.Physical;
    }

    // 1回構えてから発動する Attacker（ChargeOnce）。
    public static bool UsesEliteCharge(EnemyManager target)
    {
        return target != null && target.data != null && target.data.UsesChargeOnceAnnouncement;
    }

    // 役割の処理で1回構える Caster・Brute。
    public static bool UsesRoleCharge(EnemyManager target)
    {
        return target != null && target.data != null && target.data.UsesRoleCharge;
    }

    // 構えを使う敵か。
    public static bool UsesChargedAttack(EnemyManager target)
    {
        return UsesBossHeavyAttack(target) || UsesEliteCharge(target) || UsesRoleCharge(target);
    }

    // ---- 予定の操作 ----

    // 戦う敵を設定し、予定を消す。
    public void SetEnemy(EnemyManager target)
    {
        enemy = target;
        Clear();
    }

    public void Clear()
    {
        plan = default;
    }

    // このターンの予告をプレイヤーに表示した。
    public void MarkTelegraphed()
    {
        plan.isTelegraphed = true;
    }

    // プレイヤーのターンの前に、次の敵の行動を決める。
    public void PrepareForPlayerTurn()
    {
        // 構え中の技を保持し、次のプレイヤーターンで再予告する。
        if (plan.isReady && plan.enemy == enemy && plan.remainingChargeTurns > 0)
        {
            plan.isTelegraphed = false;
            return;
        }

        Clear();
        if (UsesBossHeavyAttack(enemy))
        {
            SkillData heavyAttack = enemyAI.TakePendingBossHeavyAttack(enemy);
            if (heavyAttack != null)
            {
                StartCharge(heavyAttack, BossHeavyChargeTurns);
            }

            return;
        }

        if (!UsesSameTurnAnnouncement(enemy))
        {
            return;
        }

        plan = new Plan
        {
            enemy = enemy,
            // 敵のクールダウンを1ターン進めた時点で使用可能な技を予告する。
            skill = enemyAI.ChooseSkill(enemy, 1),
            isReady = true
        };
    }

    // 予告すべき技（敵の予告技）が予定されているか。
    public bool HasPlannedTelegraph()
    {
        return plan.isReady &&
            plan.enemy == enemy &&
            enemy != null &&
            enemy.data != null &&
            plan.skill != null &&
            plan.skill == enemy.data.AnnouncementSkillName;
    }

    // 手を破壊したときに、予告・構え中の技を中断する。中断したら true。
    public bool TryInterrupt(BodyPart part, bool justBroken)
    {
        // 今回の攻撃で手を壊したときだけ妨害できる（破壊済みの手への再攻撃では妨害しない）。
        if (!justBroken || part == null || part.partType != PartType.Hand)
        {
            return false;
        }

        // 敵が予告済みの行動を持っていなければ、妨害するものがない。
        bool hasTelegraphedAction =
            UsesSameTurnAnnouncement(enemy) ||
            (UsesChargedAttack(enemy) && plan.isTelegraphed);
        if (!hasTelegraphedAction || !HasPlannedTelegraph())
        {
            return false;
        }

        // 敵が倒れている、すでに中断済み、別の敵の部位のときは妨害しない。
        if (!enemy.IsAlive ||
            plan.isInterrupted ||
            part.GetComponentInParent<EnemyManager>() != enemy)
        {
            return false;
        }

        plan.isInterrupted = true;
        return true;
    }

    // 敵のターンに何をするかを決める。表示や演出は呼び出し側が行う。
    public EnemyTurnDecision DecideEnemyTurn(PlayerManager player)
    {
        bool isChargedAction = UsesChargedAttack(enemy) &&
            plan.isReady &&
            plan.enemy == enemy &&
            plan.remainingChargeTurns > 0 &&
            plan.skill == enemy.data.AnnouncementSkillName;
        if (isChargedAction && !plan.isTelegraphed)
        {
            Clear();
            return EnemyTurnDecision.Skip("予告されていない構え攻撃は実行しません。");
        }

        // 部位破壊で封印された構え技は、構えを続けない。
        bool isSealedChargedAction = isChargedAction && EnemySkillSeal.IsSealed(enemy, plan.skill);
        bool keepsCharging = isChargedAction &&
            !plan.isInterrupted &&
            !isSealedChargedAction &&
            plan.remainingChargeTurns > 1;

        if (keepsCharging)
        {
            plan.remainingChargeTurns--;
            plan.isTelegraphed = false;
            return EnemyTurnDecision.Of(EnemyTurnKind.KeepCharging, plan.skill);
        }

        if (!TryConsume(out SkillData skill, out bool isInterrupted))
        {
            if (UsesSameTurnAnnouncement(enemy))
            {
                return EnemyTurnDecision.Skip("確定済みの敵行動がないため、敵の行動を終了します。");
            }

            skill = enemyAI.ChooseSkill(enemy, 0, player, UsesBossHeavyAttack(enemy));
            bool usesChargeSkill = UsesEliteCharge(enemy) || UsesRoleCharge(enemy);
            if (usesChargeSkill && skill != null && skill == enemy.data.AnnouncementSkillName)
            {
                StartCharge(skill, SingleTurnCharge);
            }

            // ボスが重撃を構えた、または予告技を構えたら、このターンの行動を終える。
            bool startedBossHeavyStance = UsesBossHeavyAttack(enemy) && enemyAI.PendingBossHeavyAttack != null;
            bool startedCharge = usesChargeSkill && plan.isReady;
            if (startedBossHeavyStance || startedCharge)
            {
                return EnemyTurnDecision.Of(EnemyTurnKind.StartedCharge, skill);
            }
        }

        // 予告後の部位破壊で予約技が封印された場合は、敵の行動を中断する。
        if (EnemySkillSeal.IsSealed(enemy, skill))
        {
            isInterrupted = true;
        }

        if (isInterrupted)
        {
            return EnemyTurnDecision.Of(EnemyTurnKind.Interrupted, skill);
        }

        // skill が null のときは通常攻撃。
        return EnemyTurnDecision.Of(EnemyTurnKind.UseSkill, skill);
    }

    private void StartCharge(SkillData skill, int playerTurns)
    {
        plan = new Plan
        {
            enemy = enemy,
            skill = skill,
            isReady = true,
            remainingChargeTurns = playerTurns
        };
    }

    // 予定していた行動を取り出し、予定を消す。
    private bool TryConsume(out SkillData skill, out bool isInterrupted)
    {
        skill = null;
        isInterrupted = false;
        if (!plan.isReady || plan.enemy != enemy)
        {
            return false;
        }

        skill = plan.skill;
        isInterrupted = plan.isInterrupted;
        Clear();
        return true;
    }
}

// 敵のターンの行動の種類。
public enum EnemyTurnKind
{
    // 何もしない（設定の不整合など。warning に理由が入る）。
    Skip,
    // 構えを続ける。
    KeepCharging,
    // 新しく構えた。
    StartedCharge,
    // 手の破壊や封印で中断された。
    Interrupted,
    // スキルを使う（skill が null なら通常攻撃）。
    UseSkill
}

// 敵のターンに何をするかの決定。
public struct EnemyTurnDecision
{
    public EnemyTurnKind kind;
    public SkillData skill;
    public string warning;

    public static EnemyTurnDecision Of(EnemyTurnKind kind, SkillData skill)
    {
        return new EnemyTurnDecision { kind = kind, skill = skill };
    }

    public static EnemyTurnDecision Skip(string warning)
    {
        return new EnemyTurnDecision { kind = EnemyTurnKind.Skip, warning = warning };
    }
}
