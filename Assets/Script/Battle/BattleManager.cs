using DG.Tweening;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using static EnemyPartsController;

public enum BattleResult
{
    Victory,
    Defeat
}

public class BattleManager : MonoBehaviour
{
    [Header("Battle Presentation")]
    [SerializeField] private float battlePauseDuration = 0.5f;
    [SerializeField] private float dialogPauseDuration = 0.5f;
    [SerializeField] private float screenShakeDuration = 0.3f;
    [SerializeField] private float screenShakeStrength = 0.5f;
    [SerializeField] private int screenShakeVibrato = 20;
    [SerializeField] private Camera mainCamera;
    [SerializeField] private float playerBaseAccuracy = 1f;
    [SerializeField] private float enemyBaseAccuracy = 1f;

    [Header("UI References")]
    [SerializeField] private GameObject skillSelectionPanel;
    [SerializeField] private GameObject playerStatusPanel;
    [SerializeField] private GameObject skillButton;

    public event System.Action<BattleResult> BattleFinished;
    public Transform screenShakeTarget;
    public PlayerUIManager playerUI;
    public EnemyUIManager enemyUI;
    public PlayerManager player;
    private EnemyManager enemy;
    private EnemyAI enemyAI;
    // 敵の予告・構えの管理（EnemyActionPlanner.cs）。
    private EnemyActionPlanner enemyPlanner;
    private SkillVfxController skillVfx;

    public SkillVfxController SkillVfx
    {
        get
        {
            if (skillVfx == null)
            {
                skillVfx = GetComponent<SkillVfxController>() 
                    ?? gameObject.AddComponent<SkillVfxController>();
            }

            return skillVfx;
        }
    }

    // 部位の選択待ちのスキル（null なら通常攻撃）。
    private SkillData selectedPlayerSkill;
    private bool waitingTap;
    private bool isPlayerTurn;
    private bool isPartViewVisible = false;
    private bool isBattleRunning = false;
    private bool isEndingBattle = false;

    private bool CombatantsAlive => 
        player != null && 
        player.IsAlive && 
        enemy != null && 
        enemy.IsAlive;

    private bool isShowingEnemyTelegraph;
    private string[] playerActionMessages;
    private int playerInputBlockedThroughFrame = -1;
    public static BattleManager Instance;

    private void Awake()
    {
        enemyAI = GetComponent<EnemyAI>();
        enemyPlanner = new EnemyActionPlanner(enemyAI);
        Instance = this;
        HideBattleUI();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    public void Setup(EnemyManager enemymanager)
    {
        if (isBattleRunning || isEndingBattle)
        {
            Debug.LogWarning("進行中の戦闘が終了していないため、戦闘を開始できません。", this);
            return;
        }

        if (enemymanager == null || 
            !enemymanager.IsAlive || 
            player == null || 
            !player.IsAlive)
        {
            Debug.LogError("戦闘の開始には生存しているプレイヤーと敵が必要です。", this);
            return;
        }

        isBattleRunning = true;
        ResetActionState();
        ClearBattleEffects();
        skillButton.SetActive(true);
        playerStatusPanel.SetActive(true);
        playerInputBlockedThroughFrame = Time.frameCount;
        //SoundManager.instance.PlayBattleBGM();
        SoundManager.instance.PlayBattleBGM(enemymanager.data != null ? enemymanager.data.Battlebgm : null);

        enemyUI.gameObject.SetActive(true);
        enemy = enemymanager;
        enemyPlanner.SetEnemy(enemy);
        enemy.ClearCounter();
        enemy.SetPartViewVisible(isPartViewVisible);
        if (enemy.data != null && 
            enemy.data.role == EnemyRole.Tank &&
            enemy.GetComponent<SkillCooldowns>() == null)
        {
            enemy.gameObject.AddComponent<SkillCooldowns>();
        }

        if (mainCamera == null)
        {
            mainCamera = Camera.main;
        }

        enemyUI.SetupUI(enemy);
        playerUI.SetupUI(player);
        StartCoroutine(BattleLoop());
    }

    private void HideBattleUI()
    {
        skillButton.SetActive(false);
        skillSelectionPanel.SetActive(false);
        playerStatusPanel.SetActive(false);
        enemyUI.gameObject.SetActive(false);
    }

    public void ToggleSkillPanel()
    {
        if (!CanReceivePlayerInput())
        {
            return;
        }

        playerInputBlockedThroughFrame = Time.frameCount;
        skillSelectionPanel.SetActive(!skillSelectionPanel.activeSelf);
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.V))
        {
            isPartViewVisible = !isPartViewVisible;
            if (enemy != null)
            {
                enemy.SetPartViewVisible(isPartViewVisible);
            }
        }

        if (!CanReceivePlayerInput())
        {
            return;
        }

        if (skillSelectionPanel.activeSelf)
        {
            return;
        }

        if (Input.GetMouseButtonDown(0))
        {
            TryPickBodyPart(Input.mousePosition);
        }
    }

    public void OnSkillSelected(SkillData selectedSkill)
    {
        if (!CanReceivePlayerInput()) 
        {
            return;
        }

        if (enemy == null)
        {
            return;
        }

        if (!enemy.IsAlive)
        {
            return;
        }

        if (selectedSkill == null)
        {
            Debug.LogWarning("選択されたスキルがnullですわ！");
            return;
        }

        UnitBase skillTarget = selectedSkill.targetType == TargetType.Self 
            ? (UnitBase)player 
            : enemy;

        if (!SkillUseRules.CanUse(player, skillTarget, selectedSkill, out string useError))
        {
            ShowPlayerChoiceMessage(useError);
            return;
        }

        // 自分が対象ではないスキルは、部位を選んで攻撃できるものだけ使える。
        bool canAttackPart =
            SkillUseRules.IsDirectAttack(selectedSkill) &&
            selectedSkill.canTargetPart;

        if (selectedSkill.targetType != TargetType.Self && !canAttackPart)
        {
            ShowPlayerChoiceMessage(BattleMessages.CannotAttackPartWithSkill);
            return;
        }

        // クールダウンは CanUse で判定済み。
        playerInputBlockedThroughFrame = Time.frameCount;

        if (selectedSkill.targetType == TargetType.Self)
        {
            var result = SkillExecutor.Execute(player, player, selectedSkill);
            if (!result.executed)
            {
                ShowPlayerChoiceMessage(result.message);
                return;
            }

            ClearPlayerSkillSelection();
            PlaySkillEffect(selectedSkill, playerUI.GetSkillEffectPosition(mainCamera));
            playerUI.UpdateUI(player);
            skillSelectionPanel.SetActive(false);
            waitingTap = false;
            isPlayerTurn = false;
            playerActionMessages = new[]
            {
                result.message
            };
            return;
        }

        selectedPlayerSkill = selectedSkill;
        waitingTap = true;
        skillSelectionPanel.SetActive(false);
        ShowPlayerChoiceMessage(BattleMessages.ChoosePartForSkill(selectedSkill));
    }

    private void TryPickBodyPart(Vector2 screenPos)
    {
        if (EventSystem.current != null)
        {
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = screenPos
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Exists(result => result.module is UnityEngine.UI.GraphicRaycaster))
            {
                return;
            }
        }

        Vector2 worldPos = mainCamera.ScreenToWorldPoint(screenPos);
        RaycastHit2D hit = Physics2D.Raycast(worldPos, Vector2.zero);
        if (!hit.collider)
        {
            return;
        }

        var part = hit.collider.GetComponentInParent<BodyPart>();
        if (part == null)
        {
            return;
        }

        OnBodyPartTapped(part);
    }

    public void OnBodyPartTapped(BodyPart part)
    {
        if (!CanAttackPart(part))
        {
            return;
        }

        EnemyPartsController enemyParts = part.GetComponentInParent<EnemyPartsController>();
        if (enemyParts == null || part.GetComponentInParent<EnemyManager>() != enemy)
        {
            Debug.LogWarning($"部位「{part.GetPartNameJP()}」の親にEnemyPartsControllerが見つかりませんでしたわ！");
            return;
        }

        enemyParts.SetSelectedPart(part);
        if (!TryCreateAttackContext(out AttackContext ctx))
        {
            return;
        }

        // 狙いなどの効果は攻撃の試行時点で消費するため、命中判定より先に反映する。
        SkillExecutor.PreparePlayerAttack(player, ref ctx);
        waitingTap = false;
        isPlayerTurn = false;
        if (!PlayerAttackResolver.RollHit(ctx, enemy, playerBaseAccuracy))
        {
            HandlePlayerAttackMiss();
            return;
        }

        PlayAttackEffect(ctx, part);
        bool wasBroken = part.IsBroken;
        int hpBefore = enemy.hp;
        int defenseBefore = enemy.def;
        int magicDefenseBefore = enemy.mdef;
        float accuracyPenaltyBefore = enemy.GetAccuracyPenalty();
        var sealedSkillsBefore = EnemySkillSeal.GetAllSealedSkills(enemy);

        var result = enemyParts.ApplyAttack(ctx);

        bool justBroken = !wasBroken && part.IsBroken;
        bool techniqueLearned = justBroken && player.OnPartBroken(part);
        bool interrupted = enemyPlanner.TryInterrupt(part, justBroken);

        PlayerAttackResolver.TryApplyStatusEffect(ctx, enemy);
        int reflectedDamage = PlayerAttackResolver.ApplyCounterDamage(player, enemy, hpBefore);
        selectedPlayerSkill = null;

        if (enemy != null)
        {
            enemyUI.UpdateUI(enemy);
        }

        playerUI.UpdateUI(player);
        var messages = new List<string>();
        if (interrupted)
        {
            messages.Add(BattleMessages.InterruptedByHandBreak(
                enemyPlanner.PlannedSkill,
                EnemyActionPlanner.UsesBossHeavyAttack(enemy)));
        }

        messages.Add(BattleMessages.Attack(part, ctx, result));
        string breakMessage = BattleMessages.PartBreak(
            part,
            wasBroken,
            justBroken,
            Mathf.Max(0, defenseBefore - enemy.def),
            Mathf.Max(0, magicDefenseBefore - enemy.mdef),
            enemy.GetAccuracyPenalty() - accuracyPenaltyBefore);
        if (!string.IsNullOrEmpty(breakMessage))
        {
            messages.Add(breakMessage);
        }

        if (techniqueLearned)
        {
            messages.Add(BattleMessages.TechniqueLearned(part));
        }

        if (justBroken && enemy.IsAlive)
        {
            // 今回の部位破壊で新しく封印されたスキルを知らせる（すべての敵が対象）。
            foreach (SkillData skill in EnemySkillSeal.GetAllSealedSkills(enemy))
            {
                if (!sealedSkillsBefore.Contains(skill))
                {
                    messages.Add(BattleMessages.SkillSealed(skill));
                }
            }
        }

        if (reflectedDamage > 0)
        {
            messages.Add(BattleMessages.Counter(reflectedDamage));
        }

        playerActionMessages = messages.ToArray();
    }

    private void HandlePlayerAttackMiss()
    {
        selectedPlayerSkill = null;

        playerUI.UpdateUI(player);
        playerActionMessages = new[]
        {
            BattleMessages.PlayerMiss(player.name, enemy.name)
        };
    }

    private bool CanAttackPart(BodyPart part)
    {
        if (part == null ||
            !CanReceivePlayerInput() ||
            enemy == null ||
            !enemy.IsAlive)
        {
            return false;
        }

        return true;
    }

    private bool TryCreateAttackContext(out AttackContext ctx)
    {
        if (selectedPlayerSkill != null)
        {
            // スキル選択時は予約のみ行い、攻撃部位の確定後にコストを支払う。
            if (!SkillUseRules.TryPay(player, enemy, selectedPlayerSkill, out string useError))
            {
                ShowPlayerChoiceMessage(useError);
                ctx = default;
                return false;
            }

            ctx = PlayerAttackResolver.CreateSkillAttack(player, enemy, selectedPlayerSkill);
            player.GetComponent<SkillCooldowns>()?.StartCooldown(selectedPlayerSkill);
            return true;
        }

        ctx = PlayerAttackResolver.CreateNormalAttack(player, enemy);
        return true;
    }

    private void PlayAttackEffect(AttackContext ctx, BodyPart part)
    {
        if (ctx.sourceSkill == null)
        {
            return;
        }

        Collider2D collider = part.GetComponent<Collider2D>();
        PlaySkillEffect(ctx.sourceSkill, collider != null ? collider.bounds.center : part.transform.position);
    }

    public void PlaySkillEffect(SkillData skill, Vector3 worldPos)
    {
        SoundManager.instance.PlaySkillSE(skill);
        SkillVfx.Play(skill, worldPos);
    }

    private bool CanReceivePlayerInput()
    {
        var dialog = DialogTextManager.instance;
        return isBattleRunning && 
            !isEndingBattle && 
            CombatantsAlive && 
            isPlayerTurn && 
            !isShowingEnemyTelegraph &&
            Time.frameCount > playerInputBlockedThroughFrame &&
            (dialog == null || 
            (dialog.IsCompleteDisplayText && !dialog.HasPendingLines && !dialog.ConsumedClickThisFrame));
    }

    private void ShowPlayerChoiceMessage(string message)
    {
        DialogTextManager.instance.SetScenarios(new[] { message });
        playerInputBlockedThroughFrame = Time.frameCount;
    }

    private void ClearPlayerSkillSelection()
    {
        selectedPlayerSkill = null;
    }

    private void ResetActionState()
    {
        enemyPlanner?.Clear();
        ClearPlayerSkillSelection();
        enemyAI?.ResetBattleState();
        isShowingEnemyTelegraph = false;
        isPlayerTurn = false;
        waitingTap = false;
        playerActionMessages = null;
    }

    private void ResetPlayerBattleState()
    {
        if (player != null)
        {
            player.RemovePoison();
            player.ResetBattleState();
        }
    }

    private void ClearBattleEffects()
    {
        if (skillVfx != null)
        {
            skillVfx.Clear();
        }

        DOTween.Kill(this, true);
    }

    private void RemoveEnemy()
    {
        if (enemy != null)
        {
            enemy.ClearCounter();
            DOTween.Kill(enemy.transform);
            Destroy(enemy.gameObject);
        }

        enemy = null;
        enemyPlanner?.SetEnemy(null);
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        isBattleRunning = false;
        isEndingBattle = false;
        ResetActionState();
        ResetPlayerBattleState();
        ClearBattleEffects();
        RemoveEnemy();
    }

    #if UNITY_EDITOR
    public void DebugKillEnemy()
    {        
        if (!CanReceivePlayerInput() || !waitingTap)
        {
            return;
        }

        enemy.TakeDamageRaw(enemy.hp);
    }
    #endif

    private IEnumerator BattleLoop()
    {

        while (CombatantsAlive)
        {
            player.BattleEffects.BeginPlayerTurn();
            int playerActionCount = enemy.GetPlayerActionCount();
            SkillCooldowns playerCooldowns = player.GetComponent<SkillCooldowns>();
            if (playerCooldowns != null)
            {
                playerCooldowns.Tick();
            }

            enemyPlanner.PrepareForPlayerTurn();

            for (int i = 0; i < playerActionCount && CombatantsAlive; i++)
            {
                yield return StartCoroutine(PlayerActByTap(i == 0));

                if (CombatantsAlive)
                {
                    // 最初の行動で脚を破壊した場合は、同じターンから追加行動を許可する。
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
            yield return new WaitForSeconds(battlePauseDuration);
            yield return StartCoroutine(EnemyActCore());
            if (player != null)
            {
                player.BattleEffects.EndEnemyAction();
            }

            if (CombatantsAlive)
            {
                yield return new WaitForSeconds(battlePauseDuration);
            }
        }

        BattleResult result = player != null && player.IsAlive 
            ? BattleResult.Victory 
            : BattleResult.Defeat;
        yield return FinishBattle(result);
    }

    IEnumerator PlayerActByTap(bool isFirstActionOfTurn = false)
    {
        EnemyManager battleEnemy = enemy;
        isPlayerTurn = false;
        waitingTap = true;
        playerActionMessages = null;
        // 脚破壊による追加行動は同一ターン扱いのため、毒は最初の行動でのみ進行させる。
        int poisonDamage = isFirstActionOfTurn ? player.TickPoisonDamage() : 0;
        if (poisonDamage > 0)
        {
            playerUI.UpdateUI(player);
            var poisonMessages = new List<string>
            {
                BattleMessages.PoisonDamage(poisonDamage)
            };
            if (player.IsAlive && !player.IsPoisoned)
            {
                poisonMessages.Add(BattleMessages.PoisonCured);
            }

            yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(poisonMessages.ToArray(), dialogPauseDuration));

            if (!CombatantsAlive)
            {
                yield break;
            }
        }

        if (!isBattleRunning || isEndingBattle || enemy != battleEnemy)
        {
            yield break;
        }

        if (isFirstActionOfTurn && enemyPlanner.HasPlannedTelegraph())
        {
            isShowingEnemyTelegraph = true;
            skillSelectionPanel.SetActive(false);
            yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(BattleMessages.EnemyTelegraph(enemy, enemyPlanner), dialogPauseDuration));
            yield return null;
            if (enemy != battleEnemy)
            {
                yield break;
            }

            isShowingEnemyTelegraph = false;
            if (!isBattleRunning || isEndingBattle || player == null || !player.IsAlive || enemy == null || !enemy.IsAlive)
            {
                enemyPlanner.Clear();
                yield break;
            }

            enemyPlanner.MarkTelegraphed();
        }
        else
        {
            ShowPlayerChoiceMessage(BattleMessages.ChoosePart);
        }

        isPlayerTurn = true;

        while (waitingTap && CombatantsAlive)
        {
            yield return null;
        }

        isPlayerTurn = false;
        if (!isBattleRunning || isEndingBattle || enemy != battleEnemy)
        {
            yield break;
        }

        string[] messages = playerActionMessages;
        playerActionMessages = null;
        if (messages != null)
        {
            yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(messages, dialogPauseDuration));
        }

        if (!isBattleRunning || isEndingBattle || enemy != battleEnemy)
        {
            yield break;
        }

        if (player != null && player.IsAlive && enemy != null)
        {
            enemyUI.UpdateUI(enemy);
        }
    }

    IEnumerator EnemyActCore()
    {
        if (!CombatantsAlive)
        {
            yield break;
        }

        EnemyManager actingEnemy = enemy;

        enemy.TickDefenseBuff();
        enemy.TickMagicDefenseBuff();
        enemy.TickFrozen();
        SkillCooldowns cooldowns = enemy.GetComponent<SkillCooldowns>();
        if (cooldowns != null)
        {
            cooldowns.Tick();
        }

        enemyUI.UpdateUI(enemy);
        int burnDmg = enemy.TickBurnDamage();
        if (burnDmg > 0)
        {
            if (!CombatantsAlive)
            {
                yield break;
            }

            enemyUI.UpdateUI(enemy);
            yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(BattleMessages.BurnDamage(burnDmg), dialogPauseDuration));
        }

        yield return new WaitForSeconds(battlePauseDuration);
        if (!CombatantsAlive || enemy != actingEnemy || !isBattleRunning || isEndingBattle)
        {
            yield break;
        }

        // 何をするかは EnemyActionPlanner が決め、ここでは表示と演出だけを行う。
        EnemyTurnDecision decision = enemyPlanner.DecideEnemyTurn(player);
        switch (decision.kind)
        {
            case EnemyTurnKind.Skip:
                Debug.LogWarning(decision.warning, this);
                yield break;

            case EnemyTurnKind.KeepCharging:
                yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(
                    BattleMessages.EnemyKeepsCharging(enemy.name), dialogPauseDuration));
                yield break;

            case EnemyTurnKind.StartedCharge:
                yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(
                    BattleMessages.EnemyStartedCharge(enemy.name), dialogPauseDuration));
                yield break;

            case EnemyTurnKind.Interrupted:
                yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(
                    BattleMessages.EnemyActionInterrupted(decision.skill, enemy.name), dialogPauseDuration));
                yield break;
        }

        SkillData skill = decision.skill;

        if (skill == null)
        {
            float physicalMultiplier = enemy.BattleEffects.ConsumePhysicalMultiplier();
            float finalAcc = enemyBaseAccuracy - enemy.GetAccuracyPenalty();
            finalAcc = Mathf.Clamp01(finalAcc);
            bool hit = DamageRule.RollHit(finalAcc, 0f);
            if (!hit)
            {
                yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(BattleMessages.EnemyMiss, dialogPauseDuration));
                yield break;
            }

            SoundManager.instance.PlayButtonSE(1);
            ShakeScreen();
            int normalDamage = DamageRule.CalcNormalAttack(enemy.at, player.def);
            normalDamage = Mathf.RoundToInt(normalDamage * physicalMultiplier);
            int dmg = player.TakeDirectDamage(normalDamage);
            playerUI.UpdateUI(player);
            yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(BattleMessages.EnemyNormalAttack(dmg), dialogPauseDuration));
            yield break;
        }

        UnitBase target;
        if (skill.targetType == TargetType.Self)
        {
            target = enemy;
        }
        else
        {
            target = player;
        }

        var result = SkillExecutor.Execute(enemy, target, skill, 0f);
        if (result.executed && result.hit)
        {
            PlaySkillEffect(
                skill,
                target == enemy ? enemy.transform.position : playerUI.GetSkillEffectPosition(mainCamera));
        }

        enemyUI.UpdateUI(enemy);
        if (result.hit && skill.targetType != TargetType.Self)
        {
            if (skill.se == null)
            {
                SoundManager.instance.PlayButtonSE(1);
            }

            ShakeScreen();
        }

        playerUI.UpdateUI(player);
        yield return StartCoroutine(DialogTextManager.instance.ShowAndWait(result.message, dialogPauseDuration));
    }

    private void ShakeScreen()
    {
        screenShakeTarget.DOShakePosition(
            screenShakeDuration,
            screenShakeStrength,
            screenShakeVibrato,
            0,
            false,
            true).SetId(this);
    }

    private IEnumerator FinishBattle(BattleResult result)
    {
        if (!isBattleRunning || isEndingBattle)
        {
            yield break;
        }

        isEndingBattle = true;
        isBattleRunning = false;
        string message = BattleMessages.BattleEnd(result, enemy != null ? enemy.name : "敵");

        ResetActionState();
        ResetPlayerBattleState();
        ClearBattleEffects();
        HideBattleUI();
        RemoveEnemy();

        if (player != null)
        {
            playerUI.UpdateUI(player);
        }

        DialogTextManager.instance.SetScenarios(new[] { message });

        // 破棄の反映後に通知し、購読側が次の戦闘を開始できる状態にする。
        yield return null;
        isEndingBattle = false;
        BattleFinished?.Invoke(result);
    }
}
