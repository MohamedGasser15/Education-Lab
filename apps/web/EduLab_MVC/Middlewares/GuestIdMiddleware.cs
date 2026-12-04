namespace EduLab_MVC.Middlewares
{
    /// <summary>
    /// Ensures every visitor has a GuestId cookie so guest carts can be tracked before login.
    /// </summary>
    public class GuestIdMiddleware
    {
        private readonly RequestDelegate _next;

        /// <summary>
        /// Initializes a new instance of the <see cref="GuestIdMiddleware"/> class.
        /// </summary>
        /// <param name="next">The next middleware in the pipeline.</param>
        public GuestIdMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        /// <summary>
        /// Issues a GuestId cookie when one is not already present.
        /// </summary>
        /// <param name="context">The HTTP context.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public async Task InvokeAsync(HttpContext context)
        {
            var existingGuestId = context.Request.Cookies["GuestId"];
            if (string.IsNullOrWhiteSpace(existingGuestId) || !Guid.TryParse(existingGuestId, out _))
            {
                var guestId = Guid.NewGuid().ToString();
                context.Items["GuestId"] = guestId;
                context.Response.Cookies.Append("GuestId", guestId, new CookieOptions
                {
                    Path = "/",
                    Expires = DateTimeOffset.UtcNow.AddDays(30),
                    HttpOnly = true,
                    IsEssential = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps
                });
            }

            await _next(context);
        }
    }
}
