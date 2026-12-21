using System.Security.Claims;
using Erp.Domain.Entities;

namespace Erp.Application.Common.Interfaces;

public record AccessToken(string Token, DateTime ExpiresAtUtc, string Jti);

public interface ITokenService
{
    AccessToken CreateAccessToken(User user, IEnumerable<string> roles, IEnumerable<string> permissions);
    string CreateRefreshToken();
    string HashToken(string token);
    ClaimsPrincipal? ValidateAccessToken(string token);
}
