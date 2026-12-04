using System.Text.Json;
using EduLab_Contracts.DTOs.Enrollment;
using EduLab_Contracts.DTOs.Student;
using Xunit;

namespace EduLab.Tests.Contracts;

public class EnrollmentContractTests
{
    [Theory]
    [InlineData("{\"id\":4,\"courseId\":9,\"title\":\"Course\",\"price\":100,\"discount\":20}", null)]
    [InlineData("{\"id\":4,\"courseId\":9,\"title\":\"Course\",\"price\":100,\"discount\":20,\"categoryEnglishName\":\"Science\"}", "Science")]
    public void SharedEnrollment_AcceptsLegacyAndExpandedJson(string json, string? categoryEnglishName)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var enrollment = JsonSerializer.Deserialize<EnrollmentDto>(json, options);

        Assert.NotNull(enrollment);
        Assert.Equal(4, enrollment.Id);
        Assert.Equal(categoryEnglishName, enrollment.CategoryEnglishName);
        Assert.Equal(80m, enrollment.FinalPrice);
        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(enrollment, options));
        Assert.Equal("Course", serialized.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public void SharedStudentEnrollment_PreservesCourseAndProgressFields()
    {
        const string json = "{\"enrollmentId\":5,\"courseId\":9,\"courseTitle\":\"Course\",\"courseThumbnailUrl\":\"/image.png\",\"progressPercentage\":42.5,\"status\":\"Active\"}";
        var enrollment = JsonSerializer.Deserialize<StudentEnrollmentDto>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(enrollment);
        Assert.Equal(9, enrollment.CourseId);
        Assert.Equal(42.5m, enrollment.ProgressPercentage);
        Assert.Equal("Active", enrollment.Status);
    }
}
