using EduLab_Contracts.DTOs.Student;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EduLab_Contracts.DTOs.Student
{
    public class StudentDetailsDto
    {
        public StudentDto Student { get; set; } = new();
        public List<StudentEnrollmentDto> Enrollments { get; set; } = new();
        public StudentStatisticsDto Statistics { get; set; } = new();
        public List<StudentActivityDto> RecentActivities { get; set; } = new();
    }
}
