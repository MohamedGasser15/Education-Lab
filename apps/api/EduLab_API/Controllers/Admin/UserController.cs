using EduLab_Application.Common;
using EduLab_Application.Common.Constants;
using EduLab_Application.DTOs.Auth;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Net;
using System.Security.Claims;
using System.Text.Json;

namespace EduLab_API.Controllers.Admin
{
    /// <summary>
    /// Controller for managing user operations including retrieval, update, and deletion
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class UserController : ControllerBase
    {
        #region Dependencies

        private readonly IUserService _userService;
        private readonly ICurrentUserService _currentUserService;
        private readonly IHistoryService _historyService;
        private readonly ILogger<UserController> _logger;

        #endregion

        #region Constructor

        /// <summary>
        /// Initializes a new instance of the UserController class
        /// </summary>
        /// <param name="userService">User service for business logic operations</param>
        /// <param name="logger">Logger for tracking operations and errors</param>
        public UserController(IUserService userService, ICurrentUserService currentUserService, IHistoryService historyService, ILogger<UserController> logger)
        {
            _userService = userService;
            _currentUserService = currentUserService;
            _historyService = historyService;
            _logger = logger;
        }

        #endregion

        #region User Retrieval Endpoints

        /// <summary>
        /// Retrieves all users with their roles
        /// </summary>
        /// <returns>List of all users with role information</returns>
        [HttpGet]
        [Authorize(Policy = "ViewUsers")]
        [ProducesResponseType(typeof(IEnumerable<UserDTO>), (int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.Forbidden)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> GetAllUsers([FromQuery] int? page = null, [FromQuery] int? pageSize = null)
        {
            try
            {
                _logger.LogInformation("Retrieving all users with roles");

                List<EduLab_Application.DTOs.Auth.UserDTO> users;
                if (page.HasValue || pageSize.HasValue)
                {
                    if ((page.HasValue && page.Value < 1) || (pageSize.HasValue && pageSize.Value < 1))
                        return BadRequest(new { message = "Invalid page or pageSize" });

                    var normalizedPage = page ?? 1;
                    var normalizedPageSize = Math.Clamp(pageSize ?? 20, 1, 100);
                    if ((long)(normalizedPage - 1) * normalizedPageSize > int.MaxValue)
                        return BadRequest(new { message = "Invalid page or pageSize" });

                    users = await _userService.GetUsersPageWithRolesAsync(normalizedPage, normalizedPageSize);
                }
                else
                {
                    users = await _userService.GetAllUsersWithRolesAsync();
                }

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId))
                    await _historyService.LogOperationAsync(userId, "قام المستخدم بعرض جميع المستخدمين.", OperationType.View, HistoryMessages.UsersViewed, null, CancellationToken.None);

                _logger.LogInformation("Successfully retrieved {Count} users", users.Count);
                return Ok(users);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving all users");
                return StatusCode((int)HttpStatusCode.InternalServerError, new { message = "حدث خطأ أثناء استرجاع المستخدمين" });
            }
        }

        /// <summary>
        /// Retrieves a specific user by ID
        /// </summary>
        /// <param name="id">User identifier</param>
        /// <returns>User information if found</returns>
        [HttpGet("{id}")]
        [Authorize]
        [ProducesResponseType(typeof(UserInfoDTO), (int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.NotFound)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.BadRequest)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> GetById(string id)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    _logger.LogWarning("Get user by ID attempt with empty ID");
                    return BadRequest(new { message = "معرف المستخدم غير صالح" });
                }

                var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                                    ?? User.FindFirst("sub")?.Value;
                var canViewAllUsers = User.IsInRole(SD.Admin) ||
                                      User.HasClaim(c => string.Equals(c.Type, "ViewUsers", StringComparison.OrdinalIgnoreCase) &&
                                                         string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase));
                if (!canViewAllUsers && !string.Equals(currentUserId, id, StringComparison.Ordinal))
                {
                    return Forbid();
                }

                _logger.LogInformation("Retrieving user with ID: {UserId}", id);

                var user = await _userService.GetUserByIdAsync(id);
                if (user == null)
                {
                    _logger.LogWarning("User not found with ID: {UserId}", id);
                    return NotFound(new { message = "المستخدم غير موجود" });
                }

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId))
                    await _historyService.LogOperationAsync(userId, $"قام المستخدم بعرض بيانات المستخدم [ID: {id}] باسم \"{user.FullName}\".", OperationType.View, HistoryMessages.UserViewed,
                        JsonSerializer.Serialize(new { id }), CancellationToken.None);

                _logger.LogInformation("Successfully retrieved user with ID: {UserId}", id);
                return Ok(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving user with ID: {UserId}", id);
                return StatusCode((int)HttpStatusCode.InternalServerError, new { message = "حدث خطأ أثناء استرجاع بيانات المستخدم" });
            }
        }

        /// <summary>
        /// Retrieves the currently authenticated user
        /// </summary>
        /// <returns>Current user information</returns>
        [HttpGet("me")]
        [Authorize]
        [ProducesResponseType(typeof(UserInfoDTO), (int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.NotFound)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> GetCurrentUser()
        {
            try
            {
                var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

                if (string.IsNullOrWhiteSpace(userId))
                {
                    _logger.LogWarning("Get current user attempt with null user ID");
                    return Unauthorized(new { message = "المستخدم غير مصرح به" });
                }

                _logger.LogInformation("Retrieving current user with ID: {UserId}", userId);

                var user = await _userService.GetUserByIdAsync(userId);
                if (user == null)
                {
                    _logger.LogWarning("Current user not found with ID: {UserId}", userId);
                    return NotFound(new { message = "المستخدم غير موجود" });
                }

                _logger.LogInformation("Successfully retrieved current user with ID: {UserId}", userId);
                return Ok(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving current user");
                return StatusCode((int)HttpStatusCode.InternalServerError, new { message = "حدث خطأ أثناء استرجاع بيانات المستخدم الحالي" });
            }
        }

        #endregion

        #region Role-based User Retrieval

        /// <summary>
        /// Retrieves all instructors
        /// </summary>
        /// <returns>List of instructors</returns>
        [HttpGet("Instructors")]
        [Authorize(Policy = "ViewUsers")]
        [ProducesResponseType(typeof(IEnumerable<UserDTO>), (int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.NotFound)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.Forbidden)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> GetInstructors()
        {
            try
            {
                _logger.LogInformation("Retrieving all instructors");

                var instructors = await _userService.GetInstructorsAsync();
                if (instructors == null || instructors.Count == 0)
                {
                    _logger.LogWarning("No instructors found");
                    return NotFound(new { message = "No instructors found" });
                }

                _logger.LogInformation("Successfully retrieved {Count} instructors", instructors.Count);
                return Ok(instructors);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving instructors");
                return StatusCode((int)HttpStatusCode.InternalServerError, new { message = "حدث خطأ أثناء استرجاع المدربين" });
            }
        }

        /// <summary>
        /// Retrieves all administrators
        /// </summary>
        /// <returns>List of administrators</returns>
        [HttpGet("Admins")]
        [Authorize(Policy = "ViewUsers")]
        [ProducesResponseType(typeof(IEnumerable<UserDTO>), (int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.NotFound)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.Forbidden)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> GetAdmins()
        {
            try
            {
                _logger.LogInformation("Retrieving all admins");

                var admins = await _userService.GetAdminsAsync();
                if (admins == null || admins.Count == 0)
                {
                    _logger.LogWarning("No admins found");
                    return NotFound(new { message = "No admins found" });
                }

                _logger.LogInformation("Successfully retrieved {Count} admins", admins.Count);
                return Ok(admins);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving admins");
                return StatusCode((int)HttpStatusCode.InternalServerError, new { message = "حدث خطأ أثناء استرجاع المديرين" });
            }
        }

        #endregion

        #region User Management Endpoints

        /// <summary>
        /// Deletes a user by ID
        /// </summary>
        /// <param name="id">User identifier</param>
        /// <returns>No content if successful</returns>
        [HttpDelete("{id}")]
        [Authorize(Policy = "DeleteUser")]
        [ProducesResponseType((int)HttpStatusCode.NoContent)]
        [ProducesResponseType((int)HttpStatusCode.BadRequest)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> DeleteUser(string id)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    _logger.LogWarning("Delete user attempt with empty ID");
                    return BadRequest(new { message = "معرف المستخدم غير صالح" });
                }

                _logger.LogInformation("Deleting user with ID: {UserId}", id);

                var userInfo = await _userService.GetUserByIdAsync(id);

                var result = await _userService.DeleteUserAsync(id);

                if (!result.Success)
                {
                    _logger.LogWarning("Failed to delete user {UserId}: {ErrorMessage}", id, result.Message);
                    return BadRequest(result);
                }

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId) && userInfo != null)
                    await _historyService.LogOperationAsync(userId, $"قام المستخدم بحذف مستخدم [ID: {userInfo.Id}] باسم \"{userInfo.FullName}\".", OperationType.Delete, HistoryMessages.UserDeleted,
                        JsonSerializer.Serialize(new { id = userInfo.Id, fullName = userInfo.FullName }), CancellationToken.None);

                _logger.LogInformation("Successfully deleted user with ID: {UserId}", id);
                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while deleting user with ID: {UserId}", id);
                return StatusCode((int)HttpStatusCode.InternalServerError, new { message = "حدث خطأ أثناء حذف المستخدم" });
            }
        }


        /// <summary>
        /// Deletes multiple users by their IDs
        /// </summary>
        /// <param name="userIds">List of user identifiers</param>
        /// <returns>No content if successful</returns>
        [HttpPost("DeleteUsers")]
        [Authorize(Policy = "DeleteUser")]
        [ProducesResponseType((int)HttpStatusCode.NoContent)]
        [ProducesResponseType((int)HttpStatusCode.BadRequest)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> DeleteRangeUsers([FromBody] List<string> userIds)
        {
            try
            {
                if (userIds == null || userIds.Count == 0)
                {
                    _logger.LogWarning("Delete range users attempt with empty list");
                    return BadRequest(new { message = "لم يتم توفير أي معرفات مستخدمين" });
                }

                _logger.LogInformation("Deleting {Count} users", userIds.Count);

                var result = await _userService.DeleteRangeUserAsync(userIds);

                if (!result.Success)
                {
                    _logger.LogWarning("Failed to delete some users: {ErrorMessage}", result.Message);
                    return BadRequest(result);
                }

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId))
                {
                    var deletedNames = new List<string>();
                    foreach (var id in userIds)
                    {
                        var userInfo = await _userService.GetUserByIdAsync(id);
                        if (userInfo != null) deletedNames.Add(userInfo.FullName);
                    }
                    if (deletedNames.Any())
                        await _historyService.LogOperationAsync(userId, $"قام المستخدم بحذف مجموعة من المستخدمين: {string.Join(", ", deletedNames)}.", OperationType.Delete, HistoryMessages.UsersDeleted,
                            JsonSerializer.Serialize(new { names = string.Join(", ", deletedNames) }), CancellationToken.None);
                }

                _logger.LogInformation("Successfully deleted {Count} users", userIds.Count);
                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while deleting range of users");
                return StatusCode((int)HttpStatusCode.InternalServerError, new { message = "حدث خطأ أثناء حذف المستخدمين" });
            }
        }


        /// <summary>
        /// Updates user information
        /// </summary>
        /// <param name="dto">User update data transfer object</param>
        /// <returns>No content if successful</returns>
        [HttpPut]
        [Authorize(Policy = "EditUser")]
        [ProducesResponseType((int)HttpStatusCode.NoContent)]
        [ProducesResponseType((int)HttpStatusCode.NotFound)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.Forbidden)]
        [ProducesResponseType((int)HttpStatusCode.BadRequest)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> UpdateUser([FromBody] UpdateUserDTO dto)
        {
            try
            {
                if (dto == null)
                {
                    _logger.LogWarning("Update user attempt with null DTO");
                    return BadRequest(new { message = "Invalid user data" });
                }

                if (string.IsNullOrEmpty(dto.Id) || string.IsNullOrEmpty(dto.FullName) || string.IsNullOrEmpty(dto.Role))
                {
                    _logger.LogWarning("Update user attempt with incomplete data for user ID: {UserId}", dto.Id);
                    return BadRequest(new { message = "بيانات المستخدم غير مكتملة" });
                }

                _logger.LogInformation("Updating user with ID: {UserId}", dto.Id);

                var result = await _userService.UpdateUserAsync(dto);
                if (!result.Success)
                {
                    _logger.LogWarning("User not found or could not be updated: {UserId}", dto.Id);
                    return BadRequest(result);
                }

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId))
                    await _historyService.LogOperationAsync(userId, $"قام المستخدم بتحديث بيانات المستخدم [ID: {dto.Id}] باسم \"{dto.FullName}\".", OperationType.Edit, HistoryMessages.UserUpdated,
                        JsonSerializer.Serialize(new { id = dto.Id, fullName = dto.FullName }), CancellationToken.None);

                _logger.LogInformation("Successfully updated user with ID: {UserId}", dto.Id);
                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while updating user with ID: {UserId}", dto?.Id);
                return StatusCode((int)HttpStatusCode.InternalServerError, ApiResponse<object>.FailResponse("حدث خطأ أثناء تحديث بيانات المستخدم", new List<string> { "Unexpected server error" }));
            }
        }

        #endregion

        #region Account Locking/Unlocking Endpoints

        /// <summary>
        /// Locks user accounts for a specified duration
        /// </summary>
        /// <param name="request">Lock request containing user IDs and duration</param>
        /// <returns>Success message if successful</returns>
        [HttpPost("LockUsers")]
        [Authorize(Policy = "BlockUser")]
        [ProducesResponseType((int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.Forbidden)]
        [ProducesResponseType((int)HttpStatusCode.BadRequest)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> LockUsers([FromBody] LockUsersRequestDto request)
        {
            try
            {
                if (request == null)
                    return BadRequest(ApiResponse<object>.FailResponse("Request data is required"));

                if (request.UserIds == null || !request.UserIds.Any())
                    return BadRequest(ApiResponse<object>.FailResponse("No users selected"));

                if (request.Minutes < 0)
                    return BadRequest(ApiResponse<object>.FailResponse("Minutes must be zero or more"));

                var result = await _userService.LockUsersAsync(request.UserIds, request.Minutes);
                
                if (!result.Success)
                {
                    return BadRequest(result);
                }

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId))
                {
                    var lockedNames = new List<string>();
                    foreach (var id in request.UserIds)
                    {
                        var userInfo = await _userService.GetUserByIdAsync(id);
                        if (userInfo != null) lockedNames.Add(userInfo.FullName);
                    }
                    if (lockedNames.Any())
                        await _historyService.LogOperationAsync(userId, $"قام المستخدم بقفل حسابات المستخدمين التالية لمدة {request.Minutes} دقيقة: {string.Join(", ", lockedNames)}.", OperationType.Lock, HistoryMessages.UsersLocked,
                            JsonSerializer.Serialize(new { minutes = request.Minutes, names = string.Join(", ", lockedNames) }), CancellationToken.None);
                }

                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while locking users");
                return StatusCode((int)HttpStatusCode.InternalServerError,
                    ApiResponse<object>.FailResponse("حدث خطأ أثناء قفل حسابات المستخدمين", new List<string> { "Unexpected server error" }));
            }
        }


        /// <summary>
        /// Unlocks user accounts
        /// </summary>
        /// <param name="userIds">List of user identifiers to unlock</param>
        /// <returns>Success message if successful</returns>
        [HttpPost("UnlockUsers")]
        [Authorize(Policy = "BlockUser")]
        [ProducesResponseType((int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        [ProducesResponseType((int)HttpStatusCode.Forbidden)]
        [ProducesResponseType((int)HttpStatusCode.BadRequest)]
        [ProducesResponseType((int)HttpStatusCode.InternalServerError)]
        public async Task<IActionResult> UnlockUsers([FromBody] List<string> userIds)
        {
            try
            {
                if (userIds == null || !userIds.Any())
                {
                    _logger.LogWarning("Unlock users attempt with empty user IDs list");
                    return BadRequest("No users selected");
                }

                _logger.LogInformation("Unlocking {Count} users", userIds.Count);

                var result = await _userService.UnlockUsersAsync(userIds);

                if (!result.Success)
                {
                    return BadRequest(result);
                }

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId))
                {
                    var unlockedNames = new List<string>();
                    foreach (var id in userIds)
                    {
                        var userInfo = await _userService.GetUserByIdAsync(id);
                        if (userInfo != null) unlockedNames.Add(userInfo.FullName);
                    }
                    if (unlockedNames.Any())
                        await _historyService.LogOperationAsync(userId, $"قام المستخدم بفك قفل حسابات المستخدمين التالية: {string.Join(", ", unlockedNames)}.", OperationType.Unlock, HistoryMessages.UsersUnlocked,
                            JsonSerializer.Serialize(new { names = string.Join(", ", unlockedNames) }), CancellationToken.None);
                }

                _logger.LogInformation("Successfully unlocked {Count} users", userIds.Count);
                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while unlocking users");
                return StatusCode((int)HttpStatusCode.InternalServerError, ApiResponse<object>.FailResponse("حدث خطأ أثناء فتح قفل حسابات المستخدمين", new List<string> { "Unexpected server error" }));
            }
        }

        #endregion

        #region Language Preference

        /// <summary>
        /// Updates the preferred language for the authenticated user
        /// </summary>
        [HttpPut("preferred-language")]
        [Authorize]
        [ProducesResponseType(typeof(ApiResponse<object>), (int)HttpStatusCode.OK)]
        [ProducesResponseType((int)HttpStatusCode.BadRequest)]
        [ProducesResponseType((int)HttpStatusCode.Unauthorized)]
        public async Task<IActionResult> UpdatePreferredLanguage([FromBody] UpdatePreferredLanguageDto dto)
        {
            try
            {
                var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrWhiteSpace(userId))
                    return Unauthorized(new { message = "User not authenticated" });

                if (dto == null || string.IsNullOrWhiteSpace(dto.PreferredLanguage))
                    return BadRequest(new { message = "Preferred language is required" });

                var result = await _userService.UpdatePreferredLanguageAsync(userId, dto.PreferredLanguage);
                if (!result.Success)
                    return BadRequest(result);

                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating preferred language");
                return StatusCode((int)HttpStatusCode.InternalServerError,
                    ApiResponse<object>.FailResponse("An error occurred while updating language"));
            }
        }

        #endregion
    }
} 