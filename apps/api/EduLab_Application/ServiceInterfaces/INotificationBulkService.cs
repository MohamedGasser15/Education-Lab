using EduLab_Application.DTOs.Notification;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace EduLab_Application.ServiceInterfaces
{
    /// <summary>
    /// Focused application service for admin and instructor bulk notification targeting and dispatch.
    /// </summary>
    public interface INotificationBulkService
    {
        Task<BulkNotificationResultDto> SendBulkNotificationAsync(AdminNotificationRequestDto request);
        Task<List<string>> GetUsersByTargetAsync(NotificationTargetDto target);
        Task<BulkNotificationResultDto> SendInstructorNotificationAsync(InstructorNotificationRequestDto request, string instructorId);
        Task<List<StudentNotificationDto>> GetInstructorStudentsForNotificationAsync(string instructorId, List<string>? selectedStudentIds = null);
        Task<InstructorNotificationSummaryDto> GetInstructorNotificationSummaryAsync(string instructorId, List<string>? selectedStudentIds = null);
    }
}
