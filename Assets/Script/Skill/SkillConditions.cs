// 数値で保存されるため、追加は末尾に行う。

public enum SkillUseCondition
{
    None,
    RequiresPoison,
    RequiresHpNotFull,
    RequiresNoEmpoweredAttack,
    RequiresNoWard
}

// どの部位を壊されると封印されるか。
public enum SealedBy
{
    None,
    FaceBroken,
    AnyHandBroken,
    BothHandsBroken
}
