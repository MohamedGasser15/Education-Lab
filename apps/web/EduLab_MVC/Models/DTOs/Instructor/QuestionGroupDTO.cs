using Newtonsoft.Json;

namespace EduLab_MVC.Models.DTOs.Instructor
{
    /// <summary>
    /// Represents a question group data transfer object.
    /// </summary>
    public class QuestionGroupDTO
    {
        [JsonProperty("courseId")]
        public int CourseId { get; set; }

        [JsonProperty("courseName")]
        public string CourseName { get; set; } = string.Empty;

        [JsonProperty("courseIcon")]
        public string CourseIcon { get; set; } = string.Empty;

        [JsonProperty("courseColor")]
        public string CourseColor { get; set; } = string.Empty;

        [JsonProperty("unansweredCount")]
        public int UnansweredCount { get; set; }

        [JsonProperty("totalCount")]
        public int TotalCount { get; set; }

        [JsonProperty("questions")]
        public List<QuestionItemDTO> Questions { get; set; } = new();
    }

    /// <summary>
    /// Represents a question item data transfer object.
    /// </summary>
    public class QuestionItemDTO
    {
        [JsonProperty("id")]
        public int Id { get; set; }

        [JsonProperty("courseId")]
        public int CourseId { get; set; }

        [JsonProperty("studentName")]
        public string StudentName { get; set; } = string.Empty;

        [JsonProperty("studentAvatar")]
        public string? StudentAvatar { get; set; }

        [JsonProperty("content")]
        public string Content { get; set; } = string.Empty;

        [JsonProperty("createdAt")]
        public DateTime CreatedAt { get; set; }

        [JsonProperty("timeAgo")]
        public string TimeAgo { get; set; } = string.Empty;

        [JsonProperty("lectureName")]
        public string LectureName { get; set; } = string.Empty;

        [JsonProperty("isAnswered")]
        public bool IsAnswered { get; set; }

        [JsonProperty("repliesCount")]
        public int RepliesCount { get; set; }

        [JsonProperty("replies")]
        public List<ReplyItemDTO> Replies { get; set; } = new();
    }

    /// <summary>
    /// Represents a reply item data transfer object.
    /// </summary>
    public class ReplyItemDTO
    {
        [JsonProperty("id")]
        public int Id { get; set; }

        [JsonProperty("studentName")]
        public string StudentName { get; set; } = string.Empty;

        [JsonProperty("studentAvatar")]
        public string? StudentAvatar { get; set; }

        [JsonProperty("content")]
        public string Content { get; set; } = string.Empty;

        [JsonProperty("createdAt")]
        public DateTime CreatedAt { get; set; }

        [JsonProperty("timeAgo")]
        public string TimeAgo { get; set; } = string.Empty;

        [JsonProperty("isInstructorReply")]
        public bool IsInstructorReply { get; set; }
    }
}
