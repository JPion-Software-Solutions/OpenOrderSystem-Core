using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Core
{
    public class MaintenanceBypassToken
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public string IssuedById { get; set; } = string.Empty;
        public OosUser? IssuedBy { get; set; }

        [Required]
        public DateTime IssuedAt { get; set; }

        [Required]
        public DateTime ExpiresAt { get; set; }

        public DateTime? LastUsedAt { get; set; }
        public string? LastUsedApiCallerIp { get; set; }  // trusted
        public string? LastUsedClientReportedIp { get; set; } // untrusted but useful
    }
}
