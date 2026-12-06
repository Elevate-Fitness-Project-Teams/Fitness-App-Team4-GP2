using System;
namespace AuthService.Domain.Entities
{
    public class OtpCode
    {
        public int Id { get; set; }
        public string Email { get; set; } = null!;
        public string Code { get; set; } = null!;
        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public bool IsUsed { get; set; }
        public int FailedAttempts { get; set; }
    }
}