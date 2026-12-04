using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_MVC.Models.DTOs.Course
{

    /// <summary>
    /// Represents a course data transfer object.
    /// </summary>
    public class CourseDTO
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string ShortDescription { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Status { get; set; } = "Pending";
        public string? RejectionReason { get; set; }
        public decimal Price { get; set; }
        public decimal? Discount { get; set; }
        public string? ThumbnailUrl { get; set; }
        public DateTime CreatedAt { get; set; }
        public string InstructorId { get; set; } = string.Empty;
        public string InstructorName { get; set; } = string.Empty;
        public string? InstructorAbout { get; set; }
        public string? InstructorTitle { get; set; }
        public List<string> InstructorSubjects { get; set; } = new List<string>();
        public string? ProfileImageUrl { get; set; }
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string? CategoryEnglishName { get; set; }
        public string Level { get; set; } = string.Empty;
        public string Language { get; set; } = string.Empty;
        public int Duration { get; set; }
        public int TotalLectures { get; set; }
        public bool HasCertificate { get; set; }
        public List<string> Requirements { get; set; } = new();
        public List<string> Learnings { get; set; } = new();
        public string TargetAudience { get; set; } = string.Empty;
        public List<SectionDTO> Sections { get; set; } = new();
        public double AverageRating { get; set; }
        public int TotalRatings { get; set; }
        public Dictionary<int, int> RatingDistribution { get; set; } = new Dictionary<int, int>();
        public int EnrollmentCount { get; set; }
    }
}
