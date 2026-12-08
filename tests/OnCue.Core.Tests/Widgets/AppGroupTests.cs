using System.Text;
using OnCue.Core.Widgets;

namespace OnCue.Core.Tests.Widgets;

public class AppGroupTests
{
    /// <summary>A provisioning profile: a binary signature envelope around an XML plist (abridged, made-up team).</summary>
    private static byte[] Profile(string entitlements)
    {
        var plist = $$"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>AppIDName</key><string>OnCue</string>
              <key>ApplicationIdentifierPrefix</key><array><string>ABCDE12345</string></array>
              <key>Entitlements</key>
              <dict>
                <key>application-identifier</key><string>ABCDE12345.com.oncue.app.ABCDE12345</string>
                {{entitlements}}
                <key>get-task-allow</key><true/>
              </dict>
              <key>TeamName</key><string>Someone</string>
            </dict>
            </plist>
            """;
        byte[] envelope = [0x30, 0x82, 0x4e, 0x3c, 0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x07, 0x02, 0xa0];
        return [.. envelope, .. Encoding.UTF8.GetBytes(plist), 0xa0, 0x82, 0x0b, 0x00, 0x31];
    }

    [Fact]
    public void A_profile_gives_the_groups_the_installer_granted()
    {
        var profile = Profile("""
            <key>com.apple.security.application-groups</key>
            <array><string>group.com.oncue.app.ABCDE12345</string></array>
            """);
        Assert.Equal(["group.com.oncue.app.ABCDE12345"], AppGroups.FromProfile(profile));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<key>com.apple.security.application-groups</key><string>not an array</string>")]
    public void A_profile_without_groups_gives_none(string entitlements) => Assert.Empty(AppGroups.FromProfile(Profile(entitlements)));

    [Fact]
    public void Something_that_is_not_a_profile_gives_none()
    {
        Assert.Empty(AppGroups.FromProfile([]));
        Assert.Empty(AppGroups.FromProfile("<?xml version=\"1.0\"?><plist><dict>"u8));
        Assert.Empty(AppGroups.FromProfile("<?xml version=\"1.0\"?><plist><dict><key>Entitlements</key></plist>"u8));
    }

    [Fact]
    public void The_profile_comes_first_then_AltStore_the_bundle_id_and_the_default()
    {
        Assert.Equal(
            ["group.com.oncue.app.ABCDE12345", "group.com.oncue.app.XYZ", "group.com.oncue.app.ABCDE", AppGroups.Default],
            AppGroups.Candidates(["group.com.oncue.app.ABCDE12345", "group.*"], ["group.com.oncue.app.XYZ", "group.com.oncue.app.ABCDE12345"],
                "com.oncue.app.ABCDE"));
        Assert.Equal([AppGroups.Default], AppGroups.Candidates([], [], "com.oncue.app"));
        Assert.Equal([AppGroups.Default], AppGroups.Candidates([" "], [], null));
    }

    [Fact]
    public void A_group_both_profiles_have_comes_before_the_first_one_of_either()
    {
        // The installer granted the app two groups and the widgets only the second: both sides must pick that one.
        var app = new[] { "group.com.oncue.app", "group.com.oncue.app.ABCDE12345" };
        var widgets = new[] { "group.com.oncue.app.ABCDE12345" };
        Assert.Equal("group.com.oncue.app.ABCDE12345", AppGroups.Candidates(app, [], "com.oncue.app", widgets)[0]);
        Assert.Equal("group.com.oncue.app.ABCDE12345", AppGroups.Candidates(widgets, [], "com.oncue.app", app)[0]);

        // Nothing in common: the app keeps its own order (the i in Settings then says they aren't shared).
        Assert.Equal(["group.a", "group.b", AppGroups.Default], AppGroups.Candidates(["group.a", "group.b"], [], null, ["group.c"]));
    }

    [Fact]
    public void Settings_says_whether_the_widgets_have_the_group_OnCue_writes_to()
    {
        Assert.True(AppGroups.Describe(["group.a"], ["group.a"], "group.a").Shared);
        Assert.False(AppGroups.Describe(["group.a"], [], "group.a").Shared);
        Assert.False(AppGroups.Describe(["group.a"], null, "group.a").Shared);
        Assert.False(AppGroups.Describe([], ["group.a"], null).Shared);
    }
}
