using Erp.Application.Common.Options;
using Erp.Application.Common.Security;
using Hangfire.Dashboard;

namespace Erp.Api.Security;

/// <summary>
/// Hangfire's dashboard is not public. It requires the hangfire.manage permission, except in
/// Development where it can be opened for convenience through configuration.
/// </summary>
public class HangfireDashboardAuthorizationFilter : IDashboardAuthorizationFilter
{
    private readonly IWebHostEnvironment _environment;
    private readonly HangfireOptions _options;

    public HangfireDashboardAuthorizationFilter(IWebHostEnvironment environment, HangfireOptions options)
    {
        _environment = environment;
        _options = options;
    }

    public bool Authorize(DashboardContext context)
    {
        if (_environment.IsDevelopment() && _options.DashboardOpenInDevelopment) return true;

        var http = context.GetHttpContext();
        return http.User?.FindAll("permission")
            .Any(c => string.Equals(c.Value, Permissions.Hangfire.Manage, StringComparison.OrdinalIgnoreCase)) == true;
    }
}
