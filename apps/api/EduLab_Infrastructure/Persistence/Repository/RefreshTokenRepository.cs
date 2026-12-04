using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using EduLab_Infrastructure.DB;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;
using System.Text;

namespace EduLab_Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// Repository implementation for managing refresh tokens in the database.
    /// </summary>
    public class RefreshTokenRepository : IRefreshTokenRepository
    {
        private readonly ApplicationDbContext _context;
        private readonly ILogger<RefreshTokenRepository> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="RefreshTokenRepository"/> class.
        /// </summary>
        /// <param name="context">The application database context.</param>
        /// <param name="logger">The logger instance.</param>
        public RefreshTokenRepository(ApplicationDbContext context, ILogger<RefreshTokenRepository> logger)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        #region Token Management Methods

        /// <summary>
        /// Saves a new refresh token for the specified user.
        /// </summary>
        /// <param name="userId">The unique identifier of the user.</param>
        /// <param name="refreshToken">The refresh token value.</param>
        /// <param name="expiry">The expiration date and time of the token.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        /// <exception cref="ArgumentException">Thrown when input parameters are invalid.</exception>
        /// <exception cref="DbUpdateException">Thrown when database update fails.</exception>
        public async Task SaveRefreshTokenAsync(string userId, string refreshToken, DateTime expiry)
        {
            try
            {
                // Validate input parameters
                if (string.IsNullOrEmpty(userId))
                    throw new ArgumentException("User ID cannot be null or empty.", nameof(userId));

                if (string.IsNullOrEmpty(refreshToken))
                    throw new ArgumentException("Refresh token cannot be null or empty.", nameof(refreshToken));

                if (expiry <= DateTime.UtcNow)
                    throw new ArgumentException("Expiry date must be in the future.", nameof(expiry));

                _logger.LogInformation("Saving refresh token for user {UserId}", userId);

                var token = new RefreshToken
                {
                    UserId = userId,
                    Token = HashToken(refreshToken),
                    Expiry = expiry,
                    CreatedAt = DateTime.UtcNow,
                    IsRevoked = false
                };

                _context.RefreshTokens.Add(token);
                await _context.SaveChangesAsync();

                _logger.LogInformation("Refresh token saved successfully for user {UserId}", userId);
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Invalid argument while saving refresh token for user {UserId}", userId);
                throw;
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Database update failed while saving refresh token for user {UserId}", userId);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred while saving refresh token for user {UserId}", userId);
                throw;
            }
        }

        /// <summary>
        /// Validates whether a refresh token is valid for the specified user.
        /// </summary>
        /// <param name="userId">The unique identifier of the user.</param>
        /// <param name="refreshToken">The refresh token to validate.</param>
        /// <returns>True if the token is valid; otherwise, false.</returns>
        /// <exception cref="ArgumentException">Thrown when input parameters are invalid.</exception>
        public async Task<bool> ValidateRefreshTokenAsync(string userId, string refreshToken)
        {
            try
            {
                // Validate input parameters
                if (string.IsNullOrEmpty(userId))
                    throw new ArgumentException("User ID cannot be null or empty.", nameof(userId));

                if (string.IsNullOrEmpty(refreshToken))
                    throw new ArgumentException("Refresh token cannot be null or empty.", nameof(refreshToken));

                _logger.LogInformation("Validating refresh token for user {UserId}", userId);

                var hashed = HashToken(refreshToken);
                var token = await _context.RefreshTokens
                    .Where(rt => rt.UserId == userId &&
                                rt.Token == hashed &&
                                rt.Expiry > DateTime.UtcNow &&
                                !rt.IsRevoked)
                    .FirstOrDefaultAsync();

                bool isValid = token != null;

                _logger.LogInformation("Refresh token validation for user {UserId}: {IsValid}", userId, isValid);

                return isValid;
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Invalid argument while validating refresh token for user {UserId}", userId);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred while validating refresh token for user {UserId}", userId);
                throw;
            }
        }

        #endregion

        #region Token Update and Revocation Methods

        /// <summary>
        /// Updates an existing refresh token with a new one.
        /// </summary>
        /// <param name="userId">The unique identifier of the user.</param>
        /// <param name="oldRefreshToken">The old refresh token to be revoked.</param>
        /// <param name="newRefreshToken">The new refresh token.</param>
        /// <param name="newExpiry">The expiration date and time of the new token.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        /// <exception cref="ArgumentException">Thrown when input parameters are invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when old token is not found.</exception>
        public async Task UpdateRefreshTokenAsync(string userId, string oldRefreshToken, string newRefreshToken, DateTime newExpiry)
        {
            try
            {
                // Validate input parameters
                if (string.IsNullOrEmpty(userId))
                    throw new ArgumentException("User ID cannot be null or empty.", nameof(userId));

                if (string.IsNullOrEmpty(oldRefreshToken))
                    throw new ArgumentException("Old refresh token cannot be null or empty.", nameof(oldRefreshToken));

                if (string.IsNullOrEmpty(newRefreshToken))
                    throw new ArgumentException("New refresh token cannot be null or empty.", nameof(newRefreshToken));

                if (newExpiry <= DateTime.UtcNow)
                    throw new ArgumentException("New expiry date must be in the future.", nameof(newExpiry));

                _logger.LogInformation("Rotating refresh token for user {UserId}", userId);

                var hashedOld = HashToken(oldRefreshToken);
                var hashedNew = HashToken(newRefreshToken);
                var now = DateTime.UtcNow;

                if (_context.Database.IsRelational())
                {
                    await using var tx = await _context.Database.BeginTransactionAsync();
                    var rowsAffected = await _context.RefreshTokens
                        .Where(rt => rt.UserId == userId &&
                                     rt.Token == hashedOld &&
                                     !rt.IsRevoked &&
                                     rt.Expiry > now)
                        .ExecuteUpdateAsync(s => s.SetProperty(rt => rt.IsRevoked, true));

                    if (rowsAffected == 0)
                    {
                        var wasAlreadyRevoked = await _context.RefreshTokens
                            .AnyAsync(rt => rt.UserId == userId &&
                                            rt.Token == hashedOld &&
                                            rt.IsRevoked);

                        if (wasAlreadyRevoked)
                        {
                            _logger.LogWarning("Refresh token reuse detected for user {UserId}. Revoking all sessions.", userId);
                            await _context.RefreshTokens
                                .Where(rt => rt.UserId == userId && !rt.IsRevoked)
                                .ExecuteUpdateAsync(s => s.SetProperty(rt => rt.IsRevoked, true));
                            await tx.CommitAsync();
                            throw new SecurityTokenException("Refresh token reuse detected. All sessions have been revoked.");
                        }

                        throw new SecurityTokenException("Invalid or expired refresh token.");
                    }

                    _context.RefreshTokens.Add(new RefreshToken
                    {
                        UserId = userId,
                        Token = hashedNew,
                        Expiry = newExpiry,
                        CreatedAt = now,
                        IsRevoked = false
                    });
                    await _context.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                else
                {
                    var existing = await _context.RefreshTokens
                        .FirstOrDefaultAsync(rt => rt.UserId == userId &&
                                                   rt.Token == hashedOld);

                    if (existing == null)
                        throw new SecurityTokenException("Invalid refresh token.");

                    if (existing.IsRevoked)
                    {
                        _logger.LogWarning("Refresh token reuse detected for user {UserId}. Revoking all sessions.", userId);
                        var activeTokens = await _context.RefreshTokens
                            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
                            .ToListAsync();
                        foreach (var active in activeTokens)
                            active.IsRevoked = true;
                        await _context.SaveChangesAsync();
                        throw new SecurityTokenException("Refresh token reuse detected. All sessions have been revoked.");
                    }

                    if (existing.Expiry <= now)
                    {
                        existing.IsRevoked = true;
                        await _context.SaveChangesAsync();
                        throw new SecurityTokenException("Refresh token has expired.");
                    }

                    existing.IsRevoked = true;
                    _context.RefreshTokens.Add(new RefreshToken
                    {
                        UserId = userId,
                        Token = hashedNew,
                        Expiry = newExpiry,
                        CreatedAt = now,
                        IsRevoked = false
                    });
                    await _context.SaveChangesAsync();
                }

                _logger.LogInformation("Refresh token rotated successfully for user {UserId}", userId);
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Invalid argument while updating refresh token for user {UserId}", userId);
                throw;
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Database update failed while updating refresh token for user {UserId}", userId);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred while updating refresh token for user {UserId}", userId);
                throw;
            }
        }

        /// <summary>
        /// Revokes a specific refresh token for the specified user.
        /// </summary>
        /// <param name="userId">The unique identifier of the user.</param>
        /// <param name="refreshToken">The refresh token to revoke.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        /// <exception cref="ArgumentException">Thrown when input parameters are invalid.</exception>
        public async Task RevokeRefreshTokenAsync(string userId, string refreshToken)
        {
            try
            {
                // Validate input parameters
                if (string.IsNullOrEmpty(userId))
                    throw new ArgumentException("User ID cannot be null or empty.", nameof(userId));

                if (string.IsNullOrEmpty(refreshToken))
                    throw new ArgumentException("Refresh token cannot be null or empty.", nameof(refreshToken));

                _logger.LogInformation("Revoking refresh token for user {UserId}", userId);

                var hashed = HashToken(refreshToken);
                var token = await _context.RefreshTokens
                    .Where(rt => rt.UserId == userId && rt.Token == hashed)
                    .FirstOrDefaultAsync();

                if (token != null)
                {
                    token.IsRevoked = true;
                    await _context.SaveChangesAsync();
                    _logger.LogInformation("Refresh token revoked successfully for user {UserId}", userId);
                }
                else
                {
                    _logger.LogWarning("Refresh token not found for user {UserId} during revocation", userId);
                }
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Invalid argument while revoking refresh token for user {UserId}", userId);
                throw;
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Database update failed while revoking refresh token for user {UserId}", userId);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred while revoking refresh token for user {UserId}", userId);
                throw;
            }
        }

        private static string HashToken(string rawToken) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

        /// <summary>
        /// Revokes all refresh tokens for the specified user.
        /// </summary>
        /// <param name="userId">The unique identifier of the user.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        /// <exception cref="ArgumentException">Thrown when user ID is invalid.</exception>
        public async Task RevokeAllRefreshTokensAsync(string userId)
        {
            try
            {
                // Validate input parameter
                if (string.IsNullOrEmpty(userId))
                    throw new ArgumentException("User ID cannot be null or empty.", nameof(userId));

                _logger.LogInformation("Revoking all refresh tokens for user {UserId}", userId);

                var tokens = await _context.RefreshTokens
                    .Where(rt => rt.UserId == userId && !rt.IsRevoked)
                    .ToListAsync();

                if (tokens.Any())
                {
                    foreach (var token in tokens)
                    {
                        token.IsRevoked = true;
                    }

                    await _context.SaveChangesAsync();
                    _logger.LogInformation("All {TokenCount} refresh tokens revoked for user {UserId}", tokens.Count, userId);
                }
                else
                {
                    _logger.LogInformation("No active refresh tokens found for user {UserId}", userId);
                }
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Invalid argument while revoking all refresh tokens for user {UserId}", userId);
                throw;
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Database update failed while revoking all refresh tokens for user {UserId}", userId);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred while revoking all refresh tokens for user {UserId}", userId);
                throw;
            }
        }

        #endregion
    }
}