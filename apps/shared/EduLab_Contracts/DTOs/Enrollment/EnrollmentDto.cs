using System;
using System.Collections.Generic;

namespace EduLab_Contracts.DTOs.Enrollment
{
    public class EnrollmentDto
    {
        public int Id { get; set; }
        public int CourseId { get; set; }

        // Course Properties
        public string Title { get; set; } = string.Empty;
        public string ShortDescription { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public decimal? Discount { get; set; }
        public string ThumbnailUrl { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public string InstructorId { get; set; } = string.Empty;
        public string InstructorName { get; set; } = string.Empty;
        public string InstructorAbout { get; set; } = string.Empty;
        public string InstructorTitle { get; set; } = string.Empty;
        public List<string> InstructorSubjects { get; set; } = new List<string>();
        public string ProfileImageUrl { get; set; } = string.Empty;
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string? CategoryEnglishName { get; set; }
        public string Level { get; set; } = string.Empty;
        public string Language { get; set; } = string.Empty;
        public int Duration { get; set; }
        public int TotalLectures { get; set; }
        public bool HasCertificate { get; set; }
        public List<string> Requirements { get; set; } = new List<string>();
        public List<string> Learnings { get; set; } = new List<string>();
        public string TargetAudience { get; set; } = string.Empty;

        public DateTime EnrolledAt { get; set; }
        public int ProgressPercentage { get; set; }

        public decimal FinalPrice => Math.Max(0, Price - (Price * (Discount ?? 0) / 100));
        public bool HasDiscount => Discount > 0;
        public double AverageRating { get; set; }
        public int TotalRatings { get; set; }
        public Dictionary<int, int> RatingDistribution { get; set; } = new Dictionary<int, int>();
    }
}