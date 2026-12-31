using System.Collections.Generic;

// 部位破壊によるスキルの封印。条件はスキルデータの sealedBy で決める。
public static class EnemySkillSeal
{
    public static bool IsSealed(EnemyManager enemy, SkillData skill)
    {
        if (enemy == null || skill == null || skill.sealedBy == SealedBy.None)
        {
            return false;
        }

        CountBrokenParts(enemy, out int hands, out bool face);
        switch (skill.sealedBy)
        {
            case SealedBy.FaceBroken:
                return face;
            case SealedBy.AnyHandBroken:
                return hands >= 1;
            case SealedBy.BothHandsBroken:
                return hands >= 2;
            default:
                return false;
        }
    }

    public static List<SkillData> GetAllSealedSkills(EnemyManager enemy)
    {
        var sealedSkills = new List<SkillData>();
        if (enemy == null || enemy.data == null || enemy.data.skillList == null)
        {
            return sealedSkills;
        }

        foreach (SkillData skill in enemy.data.skillList)
        {
            if (skill != null && !sealedSkills.Contains(skill) && IsSealed(enemy, skill))
            {
                sealedSkills.Add(skill);
            }
        }

        return sealedSkills;
    }

    private static void CountBrokenParts(EnemyManager enemy, out int hands, out bool face)
    {
        hands = 0;
        face = false;
        foreach (BodyPart part in enemy.GetComponentsInChildren<BodyPart>(true))
        {
            // IsBroken は破壊不可部位では常に false。
            if (!part.IsBroken)
            {
                continue;
            }

            if (part.partType == PartType.Hand)
            {
                hands++;
            }
            else if (part.partType == PartType.Face)
            {
                face = true;
            }
        }
    }
}
