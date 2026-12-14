using System.Security.Cryptography;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Identity;

namespace DecisionBoard.Api.Application;

// 提供固定的假雜湊，避免帳號不存在時省略密碼驗證。
public class LoginPassword(PasswordHasher<User> hasher)
{
    public string DummyHash { get; } = hasher.HashPassword(new User(),
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
}
