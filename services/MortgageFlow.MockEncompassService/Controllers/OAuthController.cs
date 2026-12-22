using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MortgageFlow.MockEncompassService.Contracts;
using MortgageFlow.MockEncompassService.Services;

namespace MortgageFlow.MockEncompassService.Controllers;

[ApiController]
[Route("oauth")]
public sealed class OAuthController(MockTokenRegistry tokens, IOptions<MockAuthOptions> options, ILogger<OAuthController> logger) : ControllerBase
{
    [HttpPost("token")]
    [Consumes("application/x-www-form-urlencoded")]
    public ActionResult<TokenResponse> Token([FromForm] TokenRequest request)
    {
        if (!string.Equals(request.GrantType, "client_credentials", StringComparison.Ordinal) || !tokens.Authenticate(request.ClientId, request.ClientSecret, options.Value))
        {
            logger.LogWarning("Rejected mock OAuth-style token request");
            return Unauthorized(new ProblemDetails { Status = 401, Title = "Invalid mock client credentials or grant type." });
        }
        var lifetime = Math.Clamp(options.Value.TokenLifetimeSeconds, 30, 3600);
        return Ok(tokens.Issue(lifetime));
    }
}
