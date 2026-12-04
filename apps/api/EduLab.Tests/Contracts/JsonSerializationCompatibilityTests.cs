using System.Text.Json;
using EduLab_Application.DTOs.Auth;
using EduLab_Application.DTOs.Course;
using EduLab_Application.DTOs.Lecture;
using EduLab_Application.DTOs.Profile;
using EduLab_Application.DTOs.Section;
using EduLab_Application.DTOs.Token;
using EduLab_Contracts.DTOs.Cart;
using EduLab_Contracts.DTOs.Enrollment;
using EduLab_Contracts.DTOs.Payment;
using EduLab_Contracts.DTOs.Profile;
using EduLab_Contracts.DTOs.Student;
using EduLab_Contracts.DTOs.Support;
using Xunit;

namespace EduLab.Tests.Contracts;

public class JsonSerializationCompatibilityTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Authentication_Contracts_RoundTripWithCamelCaseWireNames()
    {
        var req = new LoginRequestDTO { Email = "learner@edulab.test", Password = "Password123!" };
        var reqJson = JsonSerializer.Serialize(req, WebJson);
        var reqBack = JsonSerializer.Deserialize<LoginRequestDTO>(reqJson, WebJson);
        Assert.Equal("learner@edulab.test", reqBack?.Email);

        var resp = new LoginResponseDTO
        {
            User = new UserDTO { Id = "u1", FullName = "Learner", Email = "learner@edulab.test", Role = "Student" },
            Token = "jwt-1",
            RefreshToken = "ref-1"
        };
        var respJson = JsonSerializer.Serialize(resp, WebJson);
        using var doc = JsonDocument.Parse(respJson);
        Assert.Equal("jwt-1", doc.RootElement.GetProperty("token").GetString());
        var respBack = JsonSerializer.Deserialize<LoginResponseDTO>(respJson, WebJson);
        Assert.Equal("u1", respBack?.User?.Id);
    }

    [Fact]
    public void CourseDetails_Contracts_RoundTripNestedCurriculum()
    {
        var course = new CourseDTO
        {
            Id = 42,
            Title = "Clean .NET 10",
            Price = 49.99m,
            Discount = 10m,
            Sections = new List<SectionDTO>
            {
                new()
                {
                    Id = 1,
                    Title = "Intro",
                    Lectures = new List<LectureDTO>
                    {
                        new()
                        {
                            Id = 10,
                            Title = "Welcome",
                            Duration = 120,
                            Resources = new List<LectureResourceDTO> { new() { Id = 5, FileName = "slides.pdf" } }
                        }
                    }
                }
            }
        };

        var json = JsonSerializer.Serialize(course, WebJson);
        var back = JsonSerializer.Deserialize<CourseDTO>(json, WebJson);

        Assert.NotNull(back);
        Assert.Equal(42, back!.Id);
        Assert.Single(back.Sections);
        Assert.Single(back.Sections[0].Lectures);
        Assert.Equal("slides.pdf", back.Sections[0].Lectures[0].Resources[0].FileName);
    }

    [Fact]
    public void StudentResponses_Contracts_RoundTripCorrectly()
    {
        var details = new StudentDetailsDto
        {
            Student = new StudentDto { Id = "s1", FullName = "Sara", Email = "sara@test.com", IsActive = true },
            Enrollments = new List<StudentEnrollmentDto>
            {
                new() { EnrollmentId = 1, CourseId = 10, CourseTitle = "C#", ProgressPercentage = 75m, Status = "Active" }
            },
            Statistics = new StudentStatisticsDto { TotalEnrollments = 1, ActiveCourses = 1, AverageProgress = 75m },
            RecentActivities = new List<StudentActivityDto>
            {
                new() { Type = "Enrollment", CourseId = 10, CourseTitle = "C#", Description = "Enrolled" }
            }
        };

        var json = JsonSerializer.Serialize(details, WebJson);
        var back = JsonSerializer.Deserialize<StudentDetailsDto>(json, WebJson);

        Assert.NotNull(back);
        Assert.Equal("sara@test.com", back!.Student.Email);
        Assert.Equal(75m, back.Enrollments[0].ProgressPercentage);
        Assert.Single(back.RecentActivities);
    }

    [Fact]
    public void SupportResponses_Contracts_RoundTripCorrectly()
    {
        var conv = new SupportConversationDto
        {
            Id = 9,
            Subject = "Billing",
            Status = "Open",
            UnreadCount = 2,
            LastMessage = "Need invoice"
        };

        var json = JsonSerializer.Serialize(conv, WebJson);
        var back = JsonSerializer.Deserialize<SupportConversationDto>(json, WebJson);
        Assert.Equal(9, back?.Id);
        Assert.Equal("Need invoice", back?.LastMessage);
    }

    [Fact]
    public void CartAndCheckout_Contracts_RoundTripCorrectly()
    {
        var cart = new CartDto
        {
            Id = 3,
            UserId = "u1",
            TotalPrice = 90m,
            Items = new List<CartItemDto>
            {
                new() { Id = 1, CourseId = 5, CourseTitle = "EF Core", CoursePrice = 90m, TotalPrice = 90m }
            }
        };
        var cartBack = JsonSerializer.Deserialize<CartDto>(JsonSerializer.Serialize(cart, WebJson), WebJson);
        Assert.Single(cartBack!.Items);
        Assert.Equal(90m, cartBack.TotalPrice);

        var checkout = new CheckoutRequest
        {
            ReturnUrl = "https://edulab.test/success",
            CancelUrl = "https://edulab.test/cancel",
            Currency = "usd",
            CourseIds = new List<int> { 5 },
            CouponCode = "SAVE10",
            IdempotencyKey = "idem-123"
        };
        var checkoutBack = JsonSerializer.Deserialize<CheckoutRequest>(JsonSerializer.Serialize(checkout, WebJson), WebJson);
        Assert.Equal("SAVE10", checkoutBack?.CouponCode);
        Assert.Equal("idem-123", checkoutBack?.IdempotencyKey);
    }

    [Fact]
    public void PaymentAndRefund_Contracts_RoundTripCorrectly()
    {
        var pay = new PaymentDto
        {
            Id = 55,
            CourseId = 7,
            CourseTitle = "Flutter",
            Amount = 45.50m,
            Status = "completed",
            StripeSessionId = "cs_test_1",
            IsRefundable = true
        };
        var payBack = JsonSerializer.Deserialize<PaymentDto>(JsonSerializer.Serialize(pay, WebJson), WebJson);
        Assert.Equal("completed", payBack?.Status);
        Assert.Equal(45.50m, payBack?.Amount);

        var refund = new AdminRefundRequestDto
        {
            Id = 4,
            PaymentId = 12,
            UserId = "u1",
            UserName = "Ali",
            UserEmail = "ali@test.com",
            CourseTitle = "Flutter",
            Amount = 30m,
            Reason = "Accidental purchase",
            Status = "Pending"
        };
        var refundBack = JsonSerializer.Deserialize<AdminRefundRequestDto>(JsonSerializer.Serialize(refund, WebJson), WebJson);
        Assert.Equal("Pending", refundBack?.Status);
        Assert.Equal(30m, refundBack?.Amount);
    }

    [Fact]
    public void EnrollmentAndProfile_Contracts_RoundTripCorrectly()
    {
        var enrollment = new EnrollmentDto
        {
            Id = 11,
            CourseId = 7,
            Title = "Dart Mastery",
            Price = 100m,
            Discount = 20m,
            ProgressPercentage = 40
        };
        var enrollBack = JsonSerializer.Deserialize<EnrollmentDto>(JsonSerializer.Serialize(enrollment, WebJson), WebJson);
        Assert.Equal(80m, enrollBack?.FinalPrice);
        Assert.Equal(40, enrollBack?.ProgressPercentage);

        var profile = new ProfileDTO
        {
            Id = "u1",
            FullName = "Nadia",
            Email = "nadia@test.com",
            SocialLinks = new SocialLinksDTO { GitHub = "https://github.com/nadia" }
        };
        var profileBack = JsonSerializer.Deserialize<ProfileDTO>(JsonSerializer.Serialize(profile, WebJson), WebJson);
        Assert.Equal("Nadia", profileBack?.FullName);
        Assert.Equal("https://github.com/nadia", profileBack?.SocialLinks.GitHub);
    }
}
