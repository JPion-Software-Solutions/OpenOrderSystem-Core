using OpenOrderSystem.Core.Services.UI.Notification.Interface;

namespace OpenOrderSystem.Core.Tests.Services.UI.Notification;

public class NotificationTargetTests
{
    [Theory]
    [InlineData("system.admin", "system.admin")]
    [InlineData("System.StaffTerm", "system.staffterm")]
    [InlineData("system.admin:JDoe@x.com", "system.admin:jdoe@x.com")]
    [InlineData("system.admin:g{Managers}", "system.admin:g{managers}")]
    public void Normalize_LowercasesWellFormedTargets(string input, string expected)
        => Assert.Equal(expected, NotificationTarget.Normalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("system.")]
    [InlineData("1sys")]
    [InlineData("system admin")]
    [InlineData("system.admin:")]
    [InlineData("system.admin:a:b")]
    [InlineData("system.admin:g{}")]
    [InlineData("system.admin:g{a b}")]
    public void TryParse_RejectsMalformedTargets(string input)
        => Assert.False(NotificationTarget.TryParse(input, out _));

    [Fact]
    public void Builders_ProduceUserAndGroupTargets()
    {
        Assert.Equal("system.admin:bob", NotificationTarget.ForUser(NotificationTarget.Admin, "Bob"));
        Assert.Equal("system.staffterm:g{cooks}", NotificationTarget.ForGroup(NotificationTarget.StaffTerminal, "Cooks"));
        Assert.Throws<ArgumentException>(() => NotificationTarget.ForUser(NotificationTarget.Admin, "a b"));
    }
}
