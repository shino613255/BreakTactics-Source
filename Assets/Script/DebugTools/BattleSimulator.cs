#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

// デバッグ用の戦闘シミュレーター（エディタ専用、ビルドには含まない）。
// ダメージ計算・スキル実行・敵AI・部位破壊はゲーム本体の処理を呼び出し、
// BattleManager の戦闘の流れ（ターン進行・予告・構え・妨害・カウンター）を演出なしで再現する。
// 予告・構えの判断（EnemyActionPlanner）と攻撃の計算（PlayerAttackResolver）は BattleManager と共通。
// BattleManager のターンの進め方を変更した場合は、Battle クラスも同様に変更すること。
public static class BattleSimulator
{
    // internal の BossRushRunState の値を Editor 側へ公開する。
    public const int ClassSkillCount = BossRushRunState.ClassSkillCount;
    public const int CommonSkillCount = BossRushRunState.CommonSkillCount;

    public enum PlayerPolicy
    {
        Standard,
        NormalAttackOnly,
        Random
    }

    [Serializable]
    public sealed class Settings
    {
        public PlayerPolicy policy = PlayerPolicy.Standard;
        [Min(1)] public int battlesPerMatchup = 100;
        [Min(1)] public int maxTurns = 60;
        // 0 の場合は実行ごとに異なる乱数を使う。
        public int seed = 0;
        public float playerCritRate = 0.02f;
        public float playerCritMultiplier = 2f;
        public float playerBaseAccuracy = 1f;
        public float enemyBaseAccuracy = 1f;
    }

    public struct BattleOutcome
    {
        public bool won;
        public bool timedOut;
        public int turns;
        public float playerHpRate;
        public string error;
    }

    public static string GetPolicyName(PlayerPolicy policy)
    {
        switch (policy)
        {
            case PlayerPolicy.Standard:
                return "標準AI";
            case PlayerPolicy.NormalAttackOnly:
                return "通常攻撃のみ";
            case PlayerPolicy.Random:
                return "ランダム行動";
            default:
                return policy.ToString();
        }
    }

    // 実行中のみ乱数・ログ設定・作業用オブジェクトを用意し、終了時に元へ戻す。
    public sealed class Session : IDisposable
    {
        private readonly Settings settings;
        private readonly GameObject host;
        private readonly EnemyAI enemyAI;
        private readonly UnityEngine.Random.State savedRandomState;
        private readonly LogType savedLogFilter;

        public Session(Settings settings)
        {
            if (!Application.isPlaying)
            {
                throw new InvalidOperationException("戦闘シミュレーターはPlayモード中に実行してください。");
            }

            this.settings = settings ?? new Settings();
            savedRandomState = UnityEngine.Random.state;
            UnityEngine.Random.InitState(this.settings.seed != 0 ? this.settings.seed : Environment.TickCount);

            // 1戦ごとの大量の通常ログを抑えるため、実行中は警告とエラーのみ出力する。
            savedLogFilter = Debug.unityLogger.filterLogType;
            Debug.unityLogger.filterLogType = LogType.Warning;

            host = new GameObject("[BattleSimulator]")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            enemyAI = host.AddComponent<EnemyAI>();
        }

        public BattleOutcome RunBattle(PlayerData playerData, IReadOnlyList<SkillData> skills, EnemyData enemyData)
        {
            GameObject playerObject = null;
            GameObject enemyObject = null;
            try
            {
                if (playerData == null || enemyData == null)
                {
                    return new BattleOutcome { error = "職業データまたは敵データが空です。" };
                }

                if (enemyData.prefab == null)
                {
                    return new BattleOutcome { error = $"敵データ「{enemyData.name}」にPrefabが設定されていません。" };
                }

                playerObject = new GameObject("[SimPlayer]")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                PlayerManager player = playerObject.AddComponent<PlayerManager>();
                player.critRate = settings.playerCritRate;
                player.critMultiplier = settings.playerCritMultiplier;
                player.Setup(playerData, skills);

                enemyObject = UnityEngine.Object.Instantiate(enemyData.prefab, new Vector3(0f, -10000f, 0f), Quaternion.identity);
                enemyObject.hideFlags = HideFlags.HideAndDontSave;
                EnemyManager enemy = enemyObject.GetComponent<EnemyManager>();
                if (enemy == null)
                {
                    return new BattleOutcome { error = $"敵データ「{enemyData.name}」のPrefabに EnemyManager がありません。" };
                }

                enemy.Setup(enemyData);
                enemyAI.ResetBattleState();
                var battle = new Battle(player, enemy, enemyAI, settings);
                return battle.Run();
            }
            catch (Exception exception)
            {
                return new BattleOutcome { error = exception.GetType().Name + ": " + exception.Message };
            }
            finally
            {
                DestroyBattleObjects(playerObject, enemyObject);
            }
        }

        private static void DestroyBattleObjects(GameObject playerObject, GameObject enemyObject)
        {
            if (enemyObject != null)
            {
                // BodyPart が枠線用に生成するマテリアルはオブジェクト破棄後も残るため、個別に破棄する。
                foreach (LineRenderer line in enemyObject.GetComponentsInChildren<LineRenderer>(true))
                {
                    if (line.gameObject.name == "ColliderView" && line.sharedMaterial != null)
                    {
                        UnityEngine.Object.DestroyImmediate(line.sharedMaterial);
                    }
                }

                UnityEngine.Object.DestroyImmediate(enemyObject);
            }

            if (playerObject != null)
            {
                UnityEngine.Object.DestroyImmediate(playerObject);
            }
        }

        public void Dispose()
        {
            if (host != null)
            {
                UnityEngine.Object.DestroyImmediate(host);
            }

            Debug.unityLogger.filterLogType = savedLogFilter;
            UnityEngine.Random.state = savedRandomState;
        }
    }

    private struct PlayerAction
    {
        public SkillData skill;
        public BodyPart part;
    }

    private sealed class Battle
    {
        // 標準AIの判断基準。
        private const float HealHpRate = 0.35f;
        private const float FrenzyMinHpRate = 0.6f;
        private const float WarCryHpRate = 0.7f;
        private const float BloodPriceMinHpRateAfterCost = 0.4f;
        private const float CounterReflectRate = 1.7f;

        private readonly PlayerManager player;
        private readonly EnemyManager enemy;
        private readonly EnemyPartsController enemyParts;
        private readonly BodyPart[] bodyParts;
        private readonly EnemyAI enemyAI;
        private readonly Settings settings;
        private readonly SkillCooldowns playerCooldowns;
        // 敵の予告・構えの管理。BattleManager と同じクラスを使う。
        private readonly EnemyActionPlanner planner;
        private int turns;

        public Battle(PlayerManager player, EnemyManager enemy, EnemyAI enemyAI, Settings settings)
        {
            this.player = player;
            this.enemy = enemy;
            this.enemyAI = enemyAI;
            this.settings = settings;
            playerCooldowns = player.GetComponent<SkillCooldowns>();
            // Editor では GetComponent が未検出時に null 扱いのオブジェクトを返すため、?? ではなく == で判定する。
            enemyParts = enemy.GetComponent<EnemyPartsController>();
            if (enemyParts == null)
            {
                enemyParts = enemy.GetComponentInChildren<EnemyPartsController>();
            }
            bodyParts = enemy.GetComponentsInChildren<BodyPart>();

            // BattleManager.Setup と同様に、タンクの敵にクールダウンを持たせる。
            if (enemy.data != null && enemy.data.role == EnemyRole.Tank &&
                enemy.GetComponent<SkillCooldowns>() == null)
            {
                enemy.gameObject.AddComponent<SkillCooldowns>();
            }

            enemy.ClearCounter();
            planner = new EnemyActionPlanner(enemyAI);
            planner.SetEnemy(enemy);
        }

        private bool CombatantsAlive => player.IsAlive && enemy.IsAlive;

        public BattleOutcome Run()
        {
            if (enemyParts == null || bodyParts.Length == 0)
            {
                return new BattleOutcome { error = $"敵「{enemy.name}」に攻撃できる部位がありません。" };
            }

            // BattleManager.BattleLoop と同じ順序で進行する。
            while (CombatantsAlive && turns < settings.maxTurns)
            {
                turns++;
                player.BattleEffects.BeginPlayerTurn();
                int playerActionCount = enemy.GetPlayerActionCount();
                if (playerCooldowns != null)
                {
                    playerCooldowns.Tick();
                }

                planner.PrepareForPlayerTurn();
                for (int i = 0; i < playerActionCount && CombatantsAlive; i++)
                {
                    PlayerAct(i == 0);
                    if (CombatantsAlive)
                    {
                        // 最初の行動で脚を破壊した場合は、同じターンから追加行動とする。
                        playerActionCount = enemy.GetPlayerActionCount();
                    }
                }

                if (!CombatantsAlive)
                {
                    break;
                }

                player.BattleEffects.EndPlayerTurn();
                enemy.BattleEffects.EndPlayerTurn();
                enemy.ClearCounter();
                EnemyAct();
                player.BattleEffects.EndEnemyAction();
            }

            return new BattleOutcome
            {
                won = player.IsAlive && !enemy.IsAlive,
                timedOut = CombatantsAlive,
                turns = turns,
                playerHpRate = player.maxHp > 0 ? Mathf.Clamp01((float)player.hp / player.maxHp) : 0f
            };
        }

        // ---- プレイヤーの行動（BattleManager.PlayerActByTap / OnSkillSelected / OnBodyPartTapped） ----

        private void PlayerAct(bool isFirstActionOfTurn)
        {
            if (isFirstActionOfTurn)
            {
                player.TickPoisonDamage();
                if (!CombatantsAlive)
                {
                    return;
                }
            }

            if (isFirstActionOfTurn && planner.HasPlannedTelegraph())
            {
                // 予告メッセージは表示済みとして扱う。
                planner.MarkTelegraphed();
            }

            PlayerAction action = ChooseAction();
            if (action.skill != null && action.skill.targetType == TargetType.Self)
            {
                if (SkillUseRules.CanUse(player, player, action.skill, out _))
                {
                    var result = SkillExecutor.Execute(player, player, action.skill);
                    if (result.executed)
                    {
                        return;
                    }
                }

                // 使用できない場合はゲームでは選び直しになるため、通常攻撃に切り替える。
                action = new PlayerAction { part = ChoosePart(null) };
            }

            if (action.part == null)
            {
                action.part = ChoosePart(action.skill);
            }

            if (action.skill != null && !CanUseAttackSkill(action.skill))
            {
                action.skill = null;
            }

            Attack(action.part, action.skill);
        }

        private void Attack(BodyPart part, SkillData skill)
        {
            AttackContext ctx;
            if (skill != null && SkillUseRules.TryPay(player, enemy, skill, out _))
            {
                ctx = PlayerAttackResolver.CreateSkillAttack(player, enemy, skill);
                if (playerCooldowns != null)
                {
                    playerCooldowns.StartCooldown(skill);
                }
            }
            else
            {
                ctx = PlayerAttackResolver.CreateNormalAttack(player, enemy);
            }

            SkillExecutor.PreparePlayerAttack(player, ref ctx);
            if (!PlayerAttackResolver.RollHit(ctx, enemy, settings.playerBaseAccuracy))
            {
                return;
            }

            bool wasBroken = part.IsBroken;
            int hpBefore = enemy.hp;
            enemyParts.SetSelectedPart(part);
            enemyParts.ApplyAttack(ctx);

            bool justBroken = !wasBroken && part.IsBroken;
            if (justBroken)
            {
                player.OnPartBroken(part);
            }

            planner.TryInterrupt(part, justBroken);
            PlayerAttackResolver.TryApplyStatusEffect(ctx, enemy);
            PlayerAttackResolver.ApplyCounterDamage(player, enemy, hpBefore);
        }

        // ---- 敵の行動（BattleManager.EnemyActCore と同じ順序。判断は EnemyActionPlanner） ----

        private void EnemyAct()
        {
            if (!CombatantsAlive)
            {
                return;
            }

            enemy.TickDefenseBuff();
            enemy.TickMagicDefenseBuff();
            enemy.TickFrozen();
            SkillCooldowns cooldowns = enemy.GetComponent<SkillCooldowns>();
            if (cooldowns != null)
            {
                cooldowns.Tick();
            }

            enemy.TickBurnDamage();
            if (!CombatantsAlive)
            {
                return;
            }

            // 何をするかは EnemyActionPlanner が決める（BattleManager と共通）。
            EnemyTurnDecision decision = planner.DecideEnemyTurn(player);
            if (decision.kind != EnemyTurnKind.UseSkill)
            {
                // 構えた・構えを続けた・中断された・行動なし のときは、このターンの行動を終える。
                return;
            }

            SkillData skill = decision.skill;

            if (skill == null)
            {
                float physicalMultiplier = enemy.BattleEffects.ConsumePhysicalMultiplier();
                float finalAccuracy = Mathf.Clamp01(settings.enemyBaseAccuracy - enemy.GetAccuracyPenalty());
                if (!DamageRule.RollHit(finalAccuracy, 0f))
                {
                    return;
                }

                int normalDamage = DamageRule.CalcNormalAttack(enemy.at, player.def);
                normalDamage = Mathf.RoundToInt(normalDamage * physicalMultiplier);
                player.TakeDirectDamage(normalDamage);
                return;
            }

            UnitBase target = skill.targetType == TargetType.Self ? (UnitBase)enemy : player;
            SkillExecutor.Execute(enemy, target, skill, 0f);
        }

        // ---- プレイヤーの判断（シミュレーター独自） ----

        private PlayerAction ChooseAction()
        {
            switch (settings.policy)
            {
                case PlayerPolicy.NormalAttackOnly:
                    return new PlayerAction { part = ChoosePart(null) };
                case PlayerPolicy.Random:
                    return ChooseRandomAction();
                default:
                    return ChooseStandardAction();
            }
        }

        private PlayerAction ChooseRandomAction()
        {
            var options = new List<SkillData> { null };
            foreach (SkillData skill in player.Skills)
            {
                if (skill == null)
                {
                    continue;
                }

                bool usable = skill.targetType == TargetType.Self
                    ? SkillUseRules.CanUse(player, player, skill, out _)
                    : CanUseAttackSkill(skill);
                if (usable)
                {
                    options.Add(skill);
                }
            }

            SkillData chosen = options[UnityEngine.Random.Range(0, options.Count)];
            BodyPart part = chosen != null && chosen.targetType == TargetType.Self
                ? null
                : bodyParts[UnityEngine.Random.Range(0, bodyParts.Length)];
            return new PlayerAction { skill = chosen, part = part };
        }

        private PlayerAction ChooseStandardAction()
        {
            var selfSkills = new List<SkillData>();
            var attackSkills = new List<SkillData>();
            foreach (SkillData skill in player.Skills)
            {
                if (skill == null)
                {
                    continue;
                }

                if (skill.targetType == TargetType.Self)
                {
                    if (SkillUseRules.CanUse(player, player, skill, out _))
                    {
                        selfSkills.Add(skill);
                    }
                }
                else if (CanUseAttackSkill(skill))
                {
                    attackSkills.Add(skill);
                }
            }

            float hpRate = player.maxHp > 0 ? (float)player.hp / player.maxHp : 0f;
            bool telegraphed = planner.HasPlannedTelegraph() && planner.IsTelegraphed && !planner.IsInterrupted;
            BodyPart unbrokenHand = FindUnbrokenPart(PartType.Hand);
            bool unstoppableHit = telegraphed && unbrokenHand == null && EnemyActionPlanner.UsesChargedAttack(enemy) && planner.RemainingChargeTurns <= 1;

            // 1. 毒状態なら解毒する。
            SkillData antidote = selfSkills.Find(s => s.HasSelfEffect(SelfEffectType.RemovePoison));
            if (player.IsPoisoned && antidote != null)
            {
                return new PlayerAction { skill = antidote };
            }

            // 2. HPが少ない場合は回復する（回復量の多い順）。
            if (hpRate <= HealHpRate)
            {
                SkillData heal = FindBestMaxHpHeal(selfSkills)
                    ?? selfSkills.Find(s => s.skillType == SkillType.Heal);
                if (heal != null)
                {
                    return new PlayerAction { skill = heal };
                }
            }

            // 3. 予告された技は、未破壊の手を壊して妨害を狙う。
            if (telegraphed && unbrokenHand != null)
            {
                return new PlayerAction { skill = ChooseBestAttack(attackSkills, unbrokenHand, true), part = unbrokenHand };
            }

            // 4. 妨害できない大技が次に来る場合は防御する。
            SkillData guard = selfSkills.Find(s => s.HasSelfEffect(SelfEffectType.Guard));
            if (unstoppableHit && guard != null)
            {
                return new PlayerAction { skill = guard };
            }

            // 5. 強化スキルを使う。
            SkillData frenzy = selfSkills.Find(s => s.HasSelfEffect(SelfEffectType.Frenzy));
            if (frenzy != null && !player.BattleEffects.IsFrenzied && hpRate >= FrenzyMinHpRate && !unstoppableHit)
            {
                return new PlayerAction { skill = frenzy };
            }

            SkillData warCry = selfSkills.Find(s => s.HasSelfEffect(SelfEffectType.EmpowerPhysical));
            if (warCry != null && player.BattleEffects.EmpoweredAttacks == 0 && hpRate <= WarCryHpRate)
            {
                return new PlayerAction { skill = warCry };
            }

            // 6. MP不足で攻撃スキルを使えない場合はMPを回復する。
            SkillData manaCharge = selfSkills.Find(s => s.skillType == SkillType.RecoverMp);
            if (manaCharge != null && player.mp < player.maxMp && player.mp < CheapestAttackMpCost())
            {
                return new PlayerAction { skill = manaCharge };
            }

            // 7. カウンター中は反射で倒れないよう、本体ダメージの小さい攻撃を選ぶ。
            if (enemy.GetCounterDamage(1) > 0)
            {
                SkillData aim = selfSkills.Find(s => s.HasSelfEffect(SelfEffectType.Aim));
                if (aim != null && !player.BattleEffects.IsAiming)
                {
                    return new PlayerAction { skill = aim };
                }

                return ChooseSafeAttackDuringCounter(attackSkills);
            }

            // 8. 部位破壊と本体ダメージの両方を評価し、最も効果の高い攻撃を選ぶ。
            return ChooseBestAttackOnAnyPart(attackSkills);
        }

        // 最大HPの割合で回復する補助スキルのうち、回復量が一番多いものを選ぶ。
        // 回復量が同じなら、ほかの効果も持つスキル（不屈の精神など）を優先する。
        private static SkillData FindBestMaxHpHeal(List<SkillData> selfSkills)
        {
            SkillData best = null;
            float bestRate = 0f;
            foreach (SkillData skill in selfSkills)
            {
                if (skill == null || skill.selfEffects == null)
                {
                    continue;
                }

                SelfEffect heal = skill.selfEffects.Find(effect => effect != null && effect.type == SelfEffectType.HealMaxHpRate);
                if (heal == null)
                {
                    continue;
                }

                bool isBetter = best == null ||
                    heal.rate > bestRate ||
                    (Mathf.Approximately(heal.rate, bestRate) && skill.selfEffects.Count > best.selfEffects.Count);
                if (isBetter)
                {
                    best = skill;
                    bestRate = heal.rate;
                }
            }

            return best;
        }

        private PlayerAction ChooseBestAttackOnAnyPart(List<SkillData> attackSkills)
        {
            PlayerAction best = new PlayerAction { part = ChoosePart(null) };
            float bestScore = float.MinValue;
            foreach (BodyPart part in bodyParts)
            {
                float weight = PartBreakWeight(part);
                foreach (SkillData skill in WithNormalAttack(attackSkills))
                {
                    if (!IsWorthHpCost(skill))
                    {
                        continue;
                    }

                    EstimateDamage(skill, part, out float mainDamage, out float partDamage);
                    float score = mainDamage + partDamage * weight;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = new PlayerAction { skill = skill, part = part };
                    }
                }
            }

            return best;
        }

        private SkillData ChooseBestAttack(List<SkillData> attackSkills, BodyPart part, bool preferPartDamage)
        {
            SkillData best = null;
            float bestScore = float.MinValue;
            foreach (SkillData skill in WithNormalAttack(attackSkills))
            {
                if (!IsWorthHpCost(skill))
                {
                    continue;
                }

                EstimateDamage(skill, part, out float mainDamage, out float partDamage);
                float score = preferPartDamage ? partDamage * 10f + mainDamage : mainDamage + partDamage;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = skill;
                }
            }

            return best;
        }

        private PlayerAction ChooseSafeAttackDuringCounter(List<SkillData> attackSkills)
        {
            BodyPart part = ChoosePart(null);
            PlayerAction best = new PlayerAction { part = part };
            float bestScore = float.MinValue;
            foreach (SkillData skill in WithNormalAttack(attackSkills))
            {
                EstimateDamage(skill, part, out float mainDamage, out float partDamage);
                // 反射で倒れる攻撃を除外し、本体ダメージが小さく部位ダメージが大きいものを選ぶ。
                if (mainDamage * CounterReflectRate >= player.hp && mainDamage < enemy.hp)
                {
                    continue;
                }

                float score = partDamage - mainDamage * CounterReflectRate;
                if (mainDamage >= enemy.hp)
                {
                    score = float.MaxValue;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = new PlayerAction { skill = skill, part = part };
                }
            }

            return best;
        }

        private IEnumerable<SkillData> WithNormalAttack(List<SkillData> attackSkills)
        {
            yield return null;
            foreach (SkillData skill in attackSkills)
            {
                yield return skill;
            }
        }

        private bool IsWorthHpCost(SkillData skill)
        {
            if (skill == null)
            {
                return true;
            }

            int hpCost = SkillUseRules.HpCost(player, skill);
            return hpCost <= 0 || player.hp - hpCost >= player.maxHp * BloodPriceMinHpRateAfterCost;
        }

        private void EstimateDamage(SkillData skill, BodyPart part, out float mainDamage, out float partDamage)
        {
            SkillType attackType = skill != null ? skill.skillType : SkillType.Physical;
            float multiplier = enemy.data != null ? enemy.data.GetPartDamageMultiplier(part.partType, attackType) : 1f;
            float accuracy = skill != null ? skill.accuracy : settings.playerBaseAccuracy;
            float hitChance = DamageRule.CalcHitChance(accuracy, enemy.evasionRate);
            float baseDamage = PlayerAttackResolver.CalculateBaseDamage(player, enemy, skill) * multiplier * hitChance;
            mainDamage = baseDamage * (skill != null ? skill.mainDamageRate : 1f);
            partDamage = part.canBreak && !part.IsBroken
                ? baseDamage * (skill != null ? skill.partDamageRate : 1f)
                : 0f;
        }

        private int CheapestAttackMpCost()
        {
            int cheapest = int.MaxValue;
            foreach (SkillData skill in player.Skills)
            {
                if (skill != null && skill.targetType != TargetType.Self && SkillUseRules.IsDirectAttack(skill))
                {
                    cheapest = Mathf.Min(cheapest, SkillUseRules.MpCost(player, skill));
                }
            }

            return cheapest == int.MaxValue ? 0 : cheapest;
        }

        private bool CanUseAttackSkill(SkillData skill)
        {
            return skill != null &&
                skill.targetType != TargetType.Self &&
                SkillUseRules.IsDirectAttack(skill) &&
                skill.canTargetPart &&
                SkillUseRules.CanUse(player, enemy, skill, out _);
        }

        // 未破壊の部位を 脚 → 顔 → 手 の順に狙い、すべて破壊済みなら倍率の高い部位を狙う。
        private BodyPart ChoosePart(SkillData skill)
        {
            BodyPart unbrokenHand = FindUnbrokenPart(PartType.Hand);
            if (planner.HasPlannedTelegraph() && planner.IsTelegraphed && !planner.IsInterrupted && unbrokenHand != null)
            {
                return unbrokenHand;
            }

            BodyPart target = FindUnbrokenPart(PartType.Leg) ?? FindUnbrokenPart(PartType.Face) ?? unbrokenHand;
            if (target != null)
            {
                return target;
            }

            SkillType attackType = skill != null ? skill.skillType : SkillType.Physical;
            BodyPart best = bodyParts[0];
            float bestMultiplier = float.MinValue;
            foreach (BodyPart part in bodyParts)
            {
                float multiplier = enemy.data != null ? enemy.data.GetPartDamageMultiplier(part.partType, attackType) : 1f;
                if (multiplier > bestMultiplier)
                {
                    bestMultiplier = multiplier;
                    best = part;
                }
            }

            return best;
        }

        private BodyPart FindUnbrokenPart(PartType partType)
        {
            foreach (BodyPart part in bodyParts)
            {
                if (part.partType == partType && part.canBreak && !part.IsBroken)
                {
                    return part;
                }
            }

            return null;
        }

        private static float PartBreakWeight(BodyPart part)
        {
            if (!part.canBreak || part.IsBroken)
            {
                return 0f;
            }

            switch (part.partType)
            {
                case PartType.Leg:
                    return 1.5f;
                case PartType.Face:
                    return 1.3f;
                case PartType.Hand:
                    return 1.1f;
                default:
                    return 1f;
            }
        }
    }
}
#endif
