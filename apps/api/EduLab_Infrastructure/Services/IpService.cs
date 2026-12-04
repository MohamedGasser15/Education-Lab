using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;

namespace EduLab_Infrastructure.Services
{
    /// <summary>
    /// Service implementation for IP address and device information
    /// </summary>
    public class IpService : IIpService
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ISessionRepository _sessionRepository;
        private readonly IHttpClientFactory? _httpClientFactory;

        public IpService(
            IHttpContextAccessor httpContextAccessor,
            ISessionRepository sessionRepository,
            IHttpClientFactory? httpClientFactory = null)
        {
            _httpContextAccessor = httpContextAccessor;
            _sessionRepository = sessionRepository;
            _httpClientFactory = httpClientFactory;
        }

        /// <summary>
        /// Gets the IP address of the current request client
        /// </summary>
        /// <returns>The client IP address</returns>
        public string GetClientIpAddress()
        {
            var context = _httpContextAccessor.HttpContext;
            if (context == null) return "Unknown";

            var ip = context.Connection.RemoteIpAddress?.ToString();

            if (IPAddress.TryParse(ip, out var address))
            {
                if (IPAddress.IsLoopback(address))
                    return "127.0.0.1";
                if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6)
                {
                    ip = address.MapToIPv4().ToString();
                }
            }

            return ip ?? "Unknown";
        }

        /// <summary>
        /// Resolves a location description from an IP address
        /// </summary>
        /// <param name="ipAddress">The IP address to resolve</param>
        /// <returns>The location description</returns>
        public async Task<string> GetLocationFromIP(string ipAddress)
        {
            if (string.IsNullOrWhiteSpace(ipAddress) ||
                ipAddress == "::1" ||
                ipAddress == "127.0.0.1" ||
                (IPAddress.TryParse(ipAddress, out var parsedIp) && IPAddress.IsLoopback(parsedIp)))
            {
                return "Cairo, Egypt (Local Development)";
            }

            try
            {
                if (!IPAddress.TryParse(ipAddress, out var validAddress) ||
                    _httpClientFactory == null)
                    return "Location Unknown";

                var httpClient = _httpClientFactory.CreateClient();
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(2));
                var response = await httpClient.GetFromJsonAsync<IpApiResponse>(
                    $"https://ipwho.is/{Uri.EscapeDataString(validAddress.ToString())}", cts.Token);
                return response?.Success == true ? $"{response.City}, {response.Country}" : "Unknown Location";
            }
            catch
            {
                return "Location Unknown";
            }
        }

        /// <summary>
        /// Gets the device information (browser and operating system) of the current request
        /// </summary>
        /// <returns>The device information string</returns>
        public string GetDeviceInfo()
        {
            var userAgent = _httpContextAccessor.HttpContext?.Request.Headers["User-Agent"].ToString() ?? "Unknown Device";

            if (string.IsNullOrEmpty(userAgent))
                return "Unknown Device";

            // Simple logic to parse the User-Agent
            string browser = "Unknown Browser";
            string os = "Unknown OS";

            // Detect the browser
            if (userAgent.Contains("Chrome")) browser = "Chrome";
            else if (userAgent.Contains("Firefox")) browser = "Firefox";
            else if (userAgent.Contains("Safari")) browser = "Safari";
            else if (userAgent.Contains("Edge")) browser = "Edge";
            else if (userAgent.Contains("Opera")) browser = "Opera";

            // Detect the operating system
            if (userAgent.Contains("Windows")) os = "Windows";
            else if (userAgent.Contains("Mac OS")) os = "macOS";
            else if (userAgent.Contains("Android")) os = "Android";
            else if (userAgent.Contains("iPhone") || userAgent.Contains("iPad")) os = "iOS";
            else if (userAgent.Contains("Linux")) os = "Linux";

            return $"{browser} on {os}";
        }

        /// <summary>
        /// Creates a session record for a user login
        /// </summary>
        /// <param name="userId">Unique identifier of the user</param>
        /// <param name="jwtToken">The JWT token issued for the session</param>
        public async Task CreateUserSessionAsync(string userId, string jwtToken)
        {
            var ipAddress = GetClientIpAddress();
            var deviceInfo = GetDeviceInfo();
            var location = await GetLocationFromIP(ipAddress);

            var newSession = new UserSession
            {
                UserId = userId,
                IPAddress = ipAddress,
                DeviceInfo = deviceInfo,
                Location = location,
                SessionToken = jwtToken
            };

            await _sessionRepository.CreateSession(newSession);
        }

        private record IpApiResponse(bool Success, string? Country, string? City);
    }
}
