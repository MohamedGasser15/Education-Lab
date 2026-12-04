using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Application.DTOs.Auth
{
    public class ExternalLoginCallbackResultDTO
    {
        public bool IsNewUser { get; set; }
        public string? Email { get; set; }
        public string? ReturnUrl { get; set; }
        public string? Message { get; set; }
        public string? Token { get; set; }
        public string? RefreshToken { get; set; }
        public DateTime RefreshTokenExpiry { get; set; }
        public bool HasPassword { get; set; }
        public bool RequiresTwoFactor { get; set; }
        public UserDTO? User { get; set; }
    }
}
