using System.Text.Json;
using EduLab_Contracts.DTOs.Profile;
using Xunit;

namespace EduLab.Tests.Contracts;

public class ProfileContractTests
{
    [Fact]
    public void SharedProfile_PreservesNestedSocialLinks()
    {
        const string json = "{\"id\":\"u1\",\"fullName\":\"Learner\",\"email\":\"learner@example.test\",\"socialLinks\":{\"linkedIn\":\"https://example.test/profile\"}}";
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var profile = JsonSerializer.Deserialize<ProfileDTO>(json, options);

        Assert.NotNull(profile);
        Assert.Equal("Learner", profile.FullName);
        Assert.Equal("https://example.test/profile", profile.SocialLinks.LinkedIn);
        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(profile, options));
        Assert.Equal("u1", serialized.RootElement.GetProperty("id").GetString());
    }
}
