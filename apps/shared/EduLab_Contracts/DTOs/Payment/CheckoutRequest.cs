using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Contracts.DTOs.Payment
{
    public class CheckoutRequest
    {
        public bool SavePaymentMethod { get; set; }
        public string ReturnUrl { get; set; } = string.Empty;
        public string? CancelUrl { get; set; }
        public string Currency { get; set; } = "usd";
        public List<int>? CourseIds { get; set; }
        public string? CouponCode { get; set; }
        public string? IdempotencyKey { get; set; }
    }
}
