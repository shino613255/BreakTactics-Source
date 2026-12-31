using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

[CreateAssetMenu(menuName = "Game/Skill/Skill Data", fileName = "Skill_")]
public class SkillData : ScriptableObject
{
    [Tooltip("チェックを入れると、プレイヤーだけが使えるスキルになる（敵は使えない）")]
    public bool playerOnly = false;

    [Header("基本")]
    public string skillName;
    [TextArea]
    public string description;

    [Header("コスト（任意）")]
    [Min(0)]
    public int mpCost = 0;
    [Min(0)]
    public int cooldown = 0;

    [Header("種別")]
    public SkillType skillType = SkillType.Physical;

    [Header("エフェクト")]
    public GameObject effectPrefab;
    public float effectDuration = 1.5f;
    public Vector2 effectOffset;

    [Header("威力")]
    [Tooltip("固定加算ダメージ/回復（使わないなら0でOK）")]
    public int power = 0;
    [Tooltip("回復スキルに掛ける倍率")]
    public float healmultiplier = 1f;

    [Header("命中率（0〜1）")]
    public float accuracy = 1f;

    [Header("クリティカル（任意）")]
    public bool canCrit = true;
    [Tooltip("クリ率の追加（0〜1）。例：0.1=+10%")]
    [Range(0f, 1f)]
    public float critBonus = 0f;

    [Header("対象")]
    public TargetType targetType = TargetType.Single;

    [Header("部位攻撃設定")]
    [Tooltip("このスキルで部位を選んで攻撃できるか")]
    public bool canTargetPart = true;
    [Tooltip("本体に入るダメージ倍率")]
    public float mainDamageRate = 1f;
    [Tooltip("部位に入るダメージ倍率")]
    public float partDamageRate = 1f;

    [Header("追加効果（状態異常）")]
    public StatusEffectData statusEffect;
    public BuffData buff;
    public DebuffData debuff;
    [Range(0f, 1f)]
    public float applyChance = 0.3f;

    [Header("命中時の追加効果")]
    [Tooltip("魔法攻撃が当たったとき、相手のMPをこの量だけ奪う（相手のMPが足りないときは残り全部）")]
    [Min(0)]
    public int mpDrain = 0;

    [Header("補助効果（自分が対象のスキル）")]
    [Tooltip("1つ以上あるときは、命中判定やダメージ計算をせず、上から順に効果をかける")]
    public List<SelfEffect> selfEffects = new List<SelfEffect>();

    [Header("特別ルール")]
    [Tooltip("使うときに支払うHP（最大HPに対する割合、切り上げ）。0なら支払わない。例：0.1 = 最大HPの10%")]
    [Range(0f, 1f)]
    public float hpCostRate = 0f;

    [Tooltip("このスキルを使える条件")]
    public SkillUseCondition useCondition = SkillUseCondition.None;

    [Tooltip("どの部位を壊されると封印されるか（敵のスキル）")]
    [FormerlySerializedAs("sealCondition")]
    public SealedBy sealedBy = SealedBy.None;

    [Tooltip("覚えた技1つにつき、ダメージに掛ける倍率を足す量。例：0.1 = 技1つごとに +10%")]
    [Min(0f)]
    public float bonusPerTechnique = 0f;

    [Tooltip("攻撃したときに自分にかけるガードの軽減率（0〜1）。0ならかけない")]
    [Range(0f, 1f)]
    public float guardOnAttack = 0f;

    [Header("効果音")]
    public AudioClip se;

    public bool GrantsBuff(BuffType type)
    {
        return skillType == SkillType.Buff && buff != null && buff.type == type;
    }

    // 補助効果に、指定した種類が含まれているか。
    public bool HasSelfEffect(SelfEffectType type)
    {
        return selfEffects != null && selfEffects.Exists(effect => effect != null && effect.type == type);
    }
}
