using System;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.ServiceInterfaces
{
    /// <summary>
    /// Framework-independent abstraction for rendering course completion certificates to image files.
    /// </summary>
    public interface ICertificateRenderer
    {
        /// <summary>
        /// Renders a certificate image and returns its public relative path (e.g. /uploads/certificates/...).
        /// </summary>
        Task<string> RenderCertificatePngAsync(
            string certificateCode,
            string studentName,
            string courseTitle,
            DateTime issuedDate,
            string verifyUrl,
            string language,
            string? instructorName = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Resolves the physical file path for an existing certificate code.
        /// </summary>
        string GetCertificateFilePath(string certificateCode);
    }
}
