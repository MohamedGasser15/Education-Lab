using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Contracts.DTOs.Wishlist
{
    public class WishlistItemDto
    {
        public int Id { get; set; }
        public int CourseId { get; set; }
        public string CourseTitle { get; set; } = string.Empty;
        public string CourseShortDescription { get; set; } = string.Empty;
        public decimal CoursePrice { get; set; }
        public decimal? CourseDiscount { get; set; }
        public string ThumbnailUrl { get; set; } = string.Empty;
        public string InstructorName { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; }
        public decimal FinalPrice => CourseDiscount > 0 ?
            Math.Max(0, CoursePrice - (CoursePrice * (CourseDiscount.Value / 100))) : CoursePrice;
        public double AverageRating { get; set; }
        public int TotalRatings { get; set; }
        public Dictionary<int, int> RatingDistribution { get; set; } = new Dictionary<int, int>();
    }
}
