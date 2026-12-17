using Api.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Api.Filters;

public sealed class PublicDemoFilter : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var action = (ControllerActionDescriptor)context.ActionDescriptor;
        var controller = action.ControllerTypeInfo.AsType();
        if (controller == typeof(QuizzesController) &&
            action.ActionName is nameof(QuizzesController.GetAll) or nameof(QuizzesController.GetById)
                or nameof(QuizzesController.Create))
        {
            return;
        }

        if (controller == typeof(CategoriesController) && action.ActionName == nameof(CategoriesController.GetAll))
        {
            return;
        }

        context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }
}
