using Academy.Domain.Academic;

namespace Academy.Domain.Academies;

public sealed class AcademyProfile
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid AcademyId { get; private set; }
    public string Name { get; private set; } = "";
    public Guid Version { get; private set; } = Guid.NewGuid();

    public RecoveryGrantPolicy RecoveryPolicy { get; private set; } = RecoveryGrantPolicy.AutomaticForExcused;

    public bool AllowTeacherOwnSettlement { get; private set; }

    public bool ChangeTeacherSettlementVisibility(bool allowed)
    {
        if (AllowTeacherOwnSettlement == allowed) return false;
        AllowTeacherOwnSettlement = allowed;
        Version = Guid.NewGuid();
        return true;
    }

    private AcademyProfile() { }

    public bool ChangeRecoveryPolicy(RecoveryGrantPolicy policy)
    {
        if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(policy));
        if (RecoveryPolicy == policy) return false;
        RecoveryPolicy = policy;
        Version = Guid.NewGuid();
        return true;
    }

    public AcademyProfile(Guid academyId, string name)
    {
        AcademyId = academyId;
        Rename(name);
    }

    public void Rename(string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 160)
            throw new ArgumentException("Academy name must contain 1 to 160 characters.", nameof(name));
        Name = name;
        Version = Guid.NewGuid();
    }
}
