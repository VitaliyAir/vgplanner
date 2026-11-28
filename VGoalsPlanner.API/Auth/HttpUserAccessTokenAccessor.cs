using System.Security.Claims;
using Microsoft.Net.Http.Headers;
using VStorage.Client.Auth;

namespace VGoalsPlanner.API.Auth
{
    /// <summary>
    /// То, что нужно SDK для режима «от имени пользователя»: текущий пользователь и его собственный токен.
    /// Singleton намеренно: SDK создаёт обработчик токена один раз, а <see cref="IHttpContextAccessor"/> возвращает
    /// запрос, который обслуживается в этот момент.
    /// </summary>
    internal sealed class HttpUserAccessTokenAccessor(IHttpContextAccessor httpContextAccessor) : IUserAccessTokenAccessor
    {
        private const string BearerPrefix = "Bearer ";

        public string? UserId => User?.FindFirst("sub")?.Value;

        public string? AccessToken
        {
            get
            {
                if (User == null)
                {
                    return null;
                }

                var header = httpContextAccessor.HttpContext!.Request.Headers[HeaderNames.Authorization].ToString();
                return header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
                    ? header[BearerPrefix.Length..].Trim()
                    : null;
            }
        }

        private ClaimsPrincipal? User =>
            httpContextAccessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user : null;
    }
}
