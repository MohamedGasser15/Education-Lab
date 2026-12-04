using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace EduLab_Domain.Entities
{
    /// <summary>
    /// Immutable server-authoritative checkout snapshot used to verify Stripe payments and webhooks.
    /// </summary>
    public class CheckoutTransaction
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(64)]
        public string ReferenceId { get; set; } = string.Empty;

        [Required]
        public string UserId { get; set; } = string.Empty;

        [ForeignKey("UserId")]
        public ApplicationUser User { get; set; } = null!;

        [Required]
        public string CourseIdsJson { get; set; } = "[]";

        [Required]
        public string ItemsSnapshotJson { get; set; } = "[]";

        [Column(TypeName = "decimal(18,2)")]
        public decimal Subtotal { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal DiscountAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal FinalAmount { get; set; }

        [Required]
        [MaxLength(10)]
        public string Currency { get; set; } = "usd";

        public int? CouponId { get; set; }

        [ForeignKey("CouponId")]
        public Coupon? Coupon { get; set; }

        public bool CouponReserved { get; set; }

        [MaxLength(120)]
        public string? StripePaymentIntentId { get; set; }

        [MaxLength(120)]
        public string? StripeSessionId { get; set; }

        [Required]
        [MaxLength(32)]
        public string Status { get; set; } = "pending";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddHours(2);

        public DateTime? CompletedAt { get; set; }
    }
}
