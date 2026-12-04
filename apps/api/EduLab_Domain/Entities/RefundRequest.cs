using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace EduLab_Domain.Entities
{
    /// <summary>
    /// Represents a user's request to refund a payment
    /// </summary>
    public class RefundRequest
    {
        public int Id { get; set; }
        public int PaymentId { get; set; }
        public string UserId { get; set; }
        public string Reason { get; set; }
        public string Status { get; set; } = "pending";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ProcessedAt { get; set; }
        public string? ProcessedBy { get; set; }
        public string? RejectionReason { get; set; }
        [Column(TypeName = "decimal(18,2)")]
        public decimal? RequestedAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal RefundedAmount { get; set; }

        public string? StripeRefundId { get; set; }

        [System.ComponentModel.DataAnnotations.MaxLength(100)]
        public string? IdempotencyKey { get; set; }

        [System.ComponentModel.DataAnnotations.MaxLength(500)]
        public string? FailureReason { get; set; }

        [ForeignKey("PaymentId")]
        public Payment Payment { get; set; }

        [ForeignKey("UserId")]
        public ApplicationUser User { get; set; }
    }
}
