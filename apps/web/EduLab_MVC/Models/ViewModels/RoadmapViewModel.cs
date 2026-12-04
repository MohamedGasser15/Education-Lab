using System.Collections.Generic;

namespace EduLab_MVC.Models.ViewModels
{
    /// <summary>
    /// View model that supplies data for the roadmap view.
    /// </summary>
    public class RoadmapViewModel
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string HeroGradient { get; set; } = string.Empty;
        public string ThemeColor { get; set; } = string.Empty;
        public string BadgeText { get; set; } = string.Empty;
        public List<RoadmapStep> Steps { get; set; } = new();
    }

    /// <summary>
    /// Represents a roadmap step.
    /// </summary>
    public class RoadmapStep
    {
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;
        public List<string> Tags { get; set; } = new();
        public string ColorClass { get; set; } = string.Empty;
        public bool IsFinal { get; set; }
    }
}
