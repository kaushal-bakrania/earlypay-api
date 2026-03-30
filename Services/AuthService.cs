using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using EarlyPayAPI.Data;
using EarlyPayAPI.DTOs.Auth;
using EarlyPayAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace EarlyPayAPI.Services;

public class AuthService(AppDbContext db, IConfiguration config) : IAuthService
{
    public async Task<AuthResponse> RegisterAsync(RegisterRequest request)
    {
        var exists = await db.Users.AnyAsync(u => u.Email == request.Email);
        if (exists)
            throw new InvalidOperationException("An account with this email already exists.");

        var user = new User
        {
            Email        = request.Email.ToLowerInvariant(),
            FullName     = request.FullName,
            // Work factor 12 means 2^12 BCrypt iterations — good balance of security and speed.
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12)
        };

        // User and account are created together so there's never a user without an account.
        var account = new Account
        {
            UserId           = user.Id,
            Balance          = 0,
            AvailableBalance = 0
        };

        db.Users.Add(user);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        return BuildAuthResponse(user);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request)
    {
        var user = await db.Users
            .FirstOrDefaultAsync(u => u.Email == request.Email.ToLowerInvariant());

        // Vague on purpose — don't reveal whether the email exists.
        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            throw new UnauthorizedAccessException("Invalid email or password.");

        return BuildAuthResponse(user);
    }

    private AuthResponse BuildAuthResponse(User user)
    {
        var expiryMinutes = config.GetValue<int>("Jwt:ExpiryMinutes");
        var expiresAt     = DateTime.UtcNow.AddMinutes(expiryMinutes);
        var token         = GenerateJwt(user, expiresAt);

        return new AuthResponse
        {
            Token     = token,
            Email     = user.Email,
            FullName  = user.FullName,
            ExpiresAt = expiresAt
        };
    }

    private string GenerateJwt(User user, DateTime expiresAt)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub,   user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Name,  user.FullName),
            new Claim(JwtRegisteredClaimNames.Jti,   Guid.NewGuid().ToString())
        };

        var key         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer:             config["Jwt:Issuer"],
            audience:           config["Jwt:Audience"],
            claims:             claims,
            expires:            expiresAt,
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
