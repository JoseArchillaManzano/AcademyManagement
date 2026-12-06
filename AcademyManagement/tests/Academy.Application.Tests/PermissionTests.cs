using Academy.Application.Academies;
using Xunit;

namespace Academy.Application.Tests;

public class PermissionTests
{
    [Theory]
    [InlineData("Owner", "academy.manage", true)]
    [InlineData("Owner", "users.manage", true)]
    [InlineData("Owner", "platform.academies.manage", false)]
    [InlineData("Teacher", "academy.manage", false)]
    [InlineData("Reception", "users.manage", false)]
    public void OnlyDefinedPermissionsAreGranted(string role, string permission, bool expected) =>
        Assert.Equal(expected, AcademyRoles.Grants(role, permission));
}
