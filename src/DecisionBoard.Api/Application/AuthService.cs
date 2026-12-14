using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using DecisionBoard.Api.Controllers.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

// 負責核對帳號密碼與讀取公開身分，密碼雜湊不會進入回應。
public class AuthService(BoardDb db, PasswordHasher<User> hasher, LoginPassword password)
{
    public async Task<UserResponse> AuthenticateAsync(string userName, string plainPassword)
    {
        var user = await db.Users.SingleOrDefaultAsync(user => user.UserName == userName);
        var result = hasher.VerifyHashedPassword(user ?? new User(), user?.PasswordHash ?? password.DummyHash,
            plainPassword);
        if (user is null || result == PasswordVerificationResult.Failed)
            throw new DomainException(ErrorCodes.InvalidCredentials, 401, "帳號或密碼錯誤");
        return UserResponse.From(user);
    }

    public Task<UserResponse> MeAsync(int userId) => db.Users
            .Where(user => user.Id == userId)
            .Select(user => new UserResponse(user.Id, user.UserName, user.DisplayName))
            .SingleAsync();
}
