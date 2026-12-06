using Academy.Domain.Academies;
using Xunit;

namespace Academy.Domain.Tests;

public class AcademyProfileTests
{
    [Fact]
    public void RenameTrimsAndAdvancesVersion()
    {
        var profile = new AcademyProfile(Guid.NewGuid(), "Centro");
        var original = profile.Version;
        profile.Rename("  Academia Norte  ");
        Assert.Equal("Academia Norte", profile.Name);
        Assert.NotEqual(original, profile.Version);
        Assert.Throws<ArgumentException>(() => profile.Rename("   "));
        Assert.Throws<ArgumentException>(() => profile.Rename(new string('x', 161)));
    }
}
