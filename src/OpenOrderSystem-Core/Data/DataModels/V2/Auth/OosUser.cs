using Microsoft.AspNetCore.Identity;
using OpenOrderSystem.Core.Utilities;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Auth;

public class OosUser : IdentityUser
{
    public string? ApiKeyId { get; private set; }
    public ApiKey? ApiKey { get; private set; }
    
    public UserFlags Flags { get; private set; }

    public static OosUser CreateSystemUser(ApiKey apiKey) => new OosUser
    {
        UserName = $"srv:{Slug.From(apiKey.Name)}:{apiKey.Id}",
        ApiKey = apiKey,
        ApiKeyId =  apiKey.Id,
        Flags = UserFlags.ServiceAccount
    };
}

[Flags]
public enum UserFlags
{
    None = 0,
    ServiceAccount = 1 << 0,
}