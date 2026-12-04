using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Authorization;
using System.Linq;

namespace EduLab_MVC.Common
{
    /// <summary>
    /// Automatically applies the "AdminArea" authorization filter to admin controllers that do not declare explicit authorization.
    /// </summary>
    public class AdminAreaAuthorizationConvention : IControllerModelConvention
    {
        /// <summary>
        /// Applies the admin authorization filter to eligible controllers.
        /// </summary>
        public void Apply(ControllerModel controller)
        {
            var isAdminArea = controller.Attributes.Any(a => a is AreaAttribute area && area.RouteValue == "Admin");
            if (!isAdminArea)
                return;

            // Apply AdminArea by default unless the controller itself declares [Authorize] or [AllowAnonymous].
            var hasControllerLevelAuth = controller.Attributes.OfType<AuthorizeAttribute>().Any()
                || controller.Attributes.OfType<AllowAnonymousAttribute>().Any();

            if (!hasControllerLevelAuth)
            {
                controller.Filters.Add(new AuthorizeFilter("AdminArea"));
            }
        }
    }
}
