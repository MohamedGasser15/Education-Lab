using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Contracts.DTOs.Student
{
    public class BulkMessageDto
    {
        public List<string> StudentIds { get; set; } = new();
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public bool SendEmail { get; set; } = true;
        public bool SendNotification { get; set; } = true;
    }
}
