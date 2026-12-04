using System.Reflection.Metadata;

namespace EduLab_MVC.Models.ViewModels
{
    /// <summary>
    /// View model that supplies data for the blog list view.
    /// </summary>
    public class BlogListViewModel
    {
        public List<Blog> Blogs { get; set; } = new();
        public int CurrentPage { get; set; }
        public int TotalPages { get; set; }
    }
    /// <summary>
    /// Represents a blog.
    /// </summary>
    public class Blog
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string ImageUrl { get; set; } = string.Empty;
        public DateTime Date { get; set; }
        public string ReadTime { get; set; } = string.Empty;
        public int Views { get; set; }
        public string AuthorName { get; set; } = string.Empty;
        public string AuthorAvatarUrl { get; set; } = string.Empty;
        public List<string> Tags { get; set; } = new List<string>();
    }
}
