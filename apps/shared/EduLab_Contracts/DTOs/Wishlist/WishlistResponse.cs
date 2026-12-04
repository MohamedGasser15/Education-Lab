using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Contracts.DTOs.Wishlist
{
    public class WishlistResponse
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int WishlistCount { get; set; }
    }
}
