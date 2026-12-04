using System;
using System.ComponentModel.DataAnnotations;

namespace EduLab_Domain.Entities
{
    /// <summary>
    /// Persistent idempotency ledger for processed Stripe webhook events.
    /// </summary>
    public class ProcessedStripeEvent
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(120)]
        public string EventId { get; set; } = string.Empty;

        [Required]
        [MaxLength(80)]
        public string EventType { get; set; } = string.Empty;

        [Required]
        [MaxLength(32)]
        public string Status { get; set; } = "processed";

        public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
    }
}
