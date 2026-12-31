public enum AttackAnnounce
{
    // 予告したターンに発動する（Attacker）。予告後に手を破壊すると中断できる。
    SameTurn,
    // 1回構えてから発動する（Attacker）。
    ChargeOnce,
    // HP減少で重撃を解禁し、2回構えてから発動する。毒・回復などの専用行動も使う（Tank）。
    HeavyAttack
}
