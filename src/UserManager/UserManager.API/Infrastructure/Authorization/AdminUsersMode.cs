using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using UserManager.API.Controllers;

namespace UserManager.API.Infrastructure.Authorization;

internal static class AdminUsersMode
{
    internal static IMvcBuilder UseAdminUsersMode(this IMvcBuilder mvc, bool firebaseEnabled, bool invitationRegistrationEnabled = false,
        bool invitationApprovalEnabled = false, bool userInvitationsEnabled = false)
    {
        mvc.ConfigureApplicationPartManager(parts => parts.FeatureProviders.Add(
            new AdminControllerProvider(firebaseEnabled, invitationRegistrationEnabled, invitationApprovalEnabled, userInvitationsEnabled)));
        if (firebaseEnabled)
        {
            mvc.ConfigureApiBehaviorOptions(options =>
            {
                var fallback = options.InvalidModelStateResponseFactory;
                options.InvalidModelStateResponseFactory = context =>
                    context.ActionDescriptor is ControllerActionDescriptor descriptor &&
                    (descriptor.ControllerTypeInfo.AsType() == typeof(FirebaseAdminUsersController) ||
                     descriptor.ControllerTypeInfo.AsType() == typeof(FirebaseAdminInvitationsController) ||
                     descriptor.ControllerTypeInfo.AsType() == typeof(UserInvitationsController) ||
                     descriptor.ControllerTypeInfo.AsType() == typeof(InvitationRegistrationController) ||
                     descriptor.ControllerTypeInfo.AsType() == typeof(InvitationMailboxController) ||
                     descriptor.ControllerTypeInfo.AsType() == typeof(InvitationApprovalController))
                        ? new BadRequestObjectResult(new ProblemDetails
                        {
                            Status = StatusCodes.Status400BadRequest,
                            Title = "入力が不正です。",
                            Extensions =
                            {
                                ["code"] = "invalid_input",
                                ["traceId"] = context.HttpContext.TraceIdentifier
                            }
                        }) { ContentTypes = { "application/problem+json" } }
                        : fallback(context);
            });
        }
        return mvc;
    }

    private sealed class AdminControllerProvider(bool firebaseEnabled, bool invitationRegistrationEnabled, bool invitationApprovalEnabled, bool userInvitationsEnabled)
        : IApplicationFeatureProvider<ControllerFeature>
    {
        /// <summary>有効化した機能のコントローラーだけを公開する。</summary>
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            if (!firebaseEnabled || !invitationRegistrationEnabled || !userInvitationsEnabled)
                feature.Controllers.Remove(typeof(UserInvitationsController).GetTypeInfo());
            if (!firebaseEnabled)
            {
                feature.Controllers.Remove(typeof(FirebaseAdminUsersController).GetTypeInfo());
                feature.Controllers.Remove(typeof(FirebaseAdminInvitationsController).GetTypeInfo());
            }
            if (!firebaseEnabled || !invitationRegistrationEnabled)
            {
                feature.Controllers.Remove(typeof(InvitationRegistrationController).GetTypeInfo());
                feature.Controllers.Remove(typeof(InvitationMailboxController).GetTypeInfo());
            }
            if (!firebaseEnabled || !invitationRegistrationEnabled || !invitationApprovalEnabled)
                feature.Controllers.Remove(typeof(InvitationApprovalController).GetTypeInfo());
        }
    }
}
