using AuthService.Features.Logout.Dtos;
using BuildingBlocks.Shared.Results;
using MediatR;

namespace AuthService.Features.Logout
{
    // RefreshToken: the caller's own refresh token. When given, only that session is ended;
    // when omitted (older clients), every session of the user is ended as before.
    public record LogoutCommand(string? RefreshToken = null) : IRequest<Result<LogoutResponse>>;

    public record LogoutRequest(string? RefreshToken);
}
