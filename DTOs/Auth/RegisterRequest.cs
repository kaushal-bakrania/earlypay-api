using System.ComponentModel.DataAnnotations;

namespace EarlyPayAPI.DTOs.Auth;

public class RegisterRequest
{
    [Required]
    [EmailAddress]
    public required string Email { get; set; }

    [Required]
    [MinLength(8, ErrorMessage = "Password must be at least 8 characters.")]
    public required string Password { get; set; }

    [Required]
    [MaxLength(200)]
    public required string FullName { get; set; }
}
