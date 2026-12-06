using AuthService.BuildingBlocks.Interfaces;
using AuthService.Domain.Entities;
using AuthService.Features.ForgotPassword.Dtos;
using AuthService.Infrastructure.Services.Interfaces;
using BuildingBlocks.Shared.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Features.ForgotPassword
{
    public class ForgotPasswordCommandHandler : IRequestHandler<ForgotPasswordCommand, Result<ForgotPasswordResponse>>
    {
        private const int OtpExpirySeconds = 600;      // 10 minutes
        private const int ResendCooldownSeconds = 30;

        private readonly IGenericRepository<ApplicationUser> _userRepo;
        private readonly IOtpRepository _otpRepository;
        private readonly IEmailService _emailService;

        public ForgotPasswordCommandHandler(
            IGenericRepository<ApplicationUser> userRepo,
            IOtpRepository otpRepository,
            IEmailService emailService)
        {
            _userRepo = userRepo;
            _otpRepository = otpRepository;
            _emailService = emailService;
        }
        public async Task<Result<ForgotPasswordResponse>> Handle(ForgotPasswordCommand request, CancellationToken cancellationToken)
        {
            // Every outcome returns the same success response, so the endpoint does not reveal
            // whether an e-mail address is registered.
            var genericResponse = new ForgotPasswordResponse(
                request.Email,
                OtpExpirySeconds,
                ResendCooldownSeconds);

            var user = await _userRepo.GetAllAsync(x => x.Email ==  request.Email).FirstOrDefaultAsync();

            if (user is null)
                return genericResponse;

            var now = DateTime.UtcNow;

            var recentOtp = await _otpRepository.GetLatestOtpAsync(request.Email);

            // Resend is allowed only after the 30-second cooldown since the last code was created.
            // Inside the cooldown no new code is sent, but the answer is the same as for any other
            // request (a 429 here would also confirm the account exists).
            if (recentOtp != null && recentOtp.CreatedAt > now.AddSeconds(-ResendCooldownSeconds))
                return genericResponse;

            var otp = _otpRepository.Generate();
            var hashedOtp = _otpRepository.Hash(otp);

            await _otpRepository.AddAsync(new OtpCode
            {
                Email = request.Email,
                Code = hashedOtp,
                CreatedAt = now,
                ExpiresAt = now.AddSeconds(OtpExpirySeconds),
                IsUsed = false
            });

            await _otpRepository.SaveChangesAsync();

            await _emailService.SendAsync(
                request.Email,
                "Your Elevate password reset code",
                $"Your verification code is {otp}. It expires in 10 minutes. " +
                "If you did not request this, you can ignore this email.",
                cancellationToken);

            return genericResponse;

        }
    }
}
