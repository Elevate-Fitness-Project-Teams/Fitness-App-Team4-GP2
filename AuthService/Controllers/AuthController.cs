using AuthService.Features.Auth.Register;
using AuthService.Features.CompleteProfile;
using AuthService.Features.ForgotPassword;
using AuthService.Features.Login;
using AuthService.Features.Logout;
using AuthService.Features.Profile.ChangePassword;
using AuthService.Features.Profile.ChangePassword.Dtos;
using AuthService.Features.Profile.UpdateUserInfo;
using AuthService.Features.Profile.UpdateUserInfo.Dtos;
using AuthService.Features.RefreshToken;
using AuthService.Features.ResetPassword;
using AuthService.Features.VerifyOtp;
using BuildingBlocks.Shared.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AuthService.Controllers
{
    public class AuthController : ApiControllerBase
    {
        private readonly IMediator _mediatR;

        public AuthController(IMediator mediatR)
        {
            _mediatR = mediatR;
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register(RegisterCommand command)
        {
            var result = await _mediatR.Send(command);
            return FromResult(result, "User registered successfully.", 201);
        }

        [Authorize]
        [HttpPost("complete-profile")]
        public async Task<IActionResult> CompleteProfile()
        {
            var result = await _mediatR.Send(new CompleteProfileCommand());
            return FromResult(result, "Profile lifecycle initiated.", 200);
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login(LoginCommand command)
        {
            var result = await _mediatR.Send(command);
            return FromResult(result, "User logged in successfully.", 200);
        }

        [HttpPost("forgot-password")]
        [AllowAnonymous]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordCommand command)
        {
            var result = await _mediatR.Send(command);

            return FromResult(result, "OTP sent successfully.", 200);
        }

        [HttpPost("verify-otp")]
        [AllowAnonymous]
        public async Task<IActionResult> VerifyOtp(VerifyOtpCommand command)
        {
            var result = await _mediatR.Send(command);

            return FromResult(result, "OTP verified successfully.", 200);
        }

        [HttpPost("reset-password")]
        [AllowAnonymous]
        public async Task<IActionResult> ResetPassword(ResetPasswordCommand command)
        {
            var result = await _mediatR.Send(command);

            return FromResult(result, "Password changed successfully.", 200);
        }

        [HttpPost("refresh-token")]
        [AllowAnonymous]
        public async Task<IActionResult> RefreshToken(RefreshTokenCommand command)
        {
            var result = await _mediatR.Send(command);

            return FromResult(result, "Token is refreshed successfully.", 200);
        }

        [HttpPost("logout")]
        [Authorize]
        public async Task<IActionResult> Logout(
            [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] LogoutRequest? request)
        {
            var result = await _mediatR.Send(new LogoutCommand(request?.RefreshToken));

            return FromResult(result, "Logged out successfully.", 200);
        }

        //For Profile Service
        [Authorize]
        [HttpPut("update-user-info")]
        public async Task<IActionResult> UpdateUserInfo([FromBody] UpdateUserInfoRequest request)
        {
            var result = await _mediatR.Send(new UpdateUserInfoCommand(request.FirstName, request.LastName, request.PhoneNumber, request.Email));

            return FromResult(result, "User info updated successfully.", 200);
        }

        //For Profile Service
        [Authorize]
        [HttpPut("change-password")]
        public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
        {
            var result = await _mediatR.Send(new ChangePasswordCommand(request.CurrentPassword, request.NewPassword, request.ConfirmPassword));

            return FromResult(result, "Password changes successfully", 200);
        }

    }
}
