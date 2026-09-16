using Kini.Api.Authentication.Sessions;

namespace Kini.Api.Authentication.Recovery;

public static class RecoveryEndpoints
{
    public static IEndpointRouteBuilder MapRecoveryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/auth/recovery").WithTags("auth").RequireRateLimiting("anonymous-auth");
        group.MapPost("/generate", GenerateRecoveryCodes.Handle).RequireSession();
        group.MapPost("/verify", RedeemRecoveryCode.Handle);
        return app;
    }
}
