namespace Academy.Domain.Students;

public sealed class Student
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid AcademyId { get; private set; }
    public string FirstName { get; private set; } = "";
    public string LastName { get; private set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public DateOnly JoinedOn { get; private set; }
    public DateOnly? LeftOn { get; private set; }

    public Student(Guid academyId, string firstName, string lastName, DateOnly joinedOn)
    {
        if (academyId == Guid.Empty) throw new ArgumentException("Academy is required.", nameof(academyId));
        AcademyId = academyId;
        JoinedOn = joinedOn;
        Rename(firstName, lastName);
    }

    public void Rename(string firstName, string lastName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(firstName);
        ArgumentException.ThrowIfNullOrWhiteSpace(lastName);
        FirstName = firstName.Trim();
        LastName = lastName.Trim();
    }

    public void EndOn(DateOnly date)
    {
        if (date < JoinedOn) throw new ArgumentOutOfRangeException(nameof(date));
        LeftOn = date;
    }

    public bool IsActiveOn(DateOnly date) => date >= JoinedOn && (LeftOn == null || date < LeftOn);
}
