using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Domain.Entities
{
    /// <summary>
    /// Represents a payment made by a user for a course
    /// </summary>
    public class Payment
    {
        public int Id { get; set; }
        public string UserId { get; set; }
        public int CourseId { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Amount { get; set; }

        [MaxLength(10)]
        public string Currency { get; set; } = "usd";

        public string PaymentMethod { get; set; }
        public string Status { get; set; }
        public DateTime PaidAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string StripeSessionId { get; set; }

        [MaxLength(120)]
        public string? PaymentIntentId { get; set; }

        [MaxLength(120)]
        public string? ChargeId { get; set; }

        public int? CheckoutTransactionId { get; set; }

        public int? CouponId { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal DiscountAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal RefundedAmount { get; set; }

        [ForeignKey("UserId")]
        public ApplicationUser User { get; set; }

        [ForeignKey("CourseId")]
        public Course Course { get; set; }
    }
}
