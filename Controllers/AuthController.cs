using DefendrAntiCheatBackend.Models;
using DefendrAntiCheatBackend.Services;
using Microsoft.AspNetCore.Mvc;

namespace DefendrAntiCheatBackend.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly AuthService _authService;

        public AuthController(AuthService authService)
        {
            _authService = authService;
        }

        [HttpPost("register")]
        public IActionResult Register([FromBody] RegisterRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return BadRequest(new { error = "Username and password are required." });
            }

            var (success, error, account) = _authService.Register(request.Username, request.Password);
            if (!success || account == null)
            {
                return BadRequest(new { error = string.IsNullOrEmpty(error) ? "Unable to register user." : error });
            }

            return Ok(new
            {
                username = account.Username,
                serverCode = account.ServerCode,
                createdAt = account.CreatedAt
            });
        }

        [HttpPost("login")]
        public IActionResult Login([FromBody] LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return BadRequest(new { error = "Username and password are required." });
            }

            var account = _authService.Login(request.Username, request.Password);
            if (account == null)
            {
                return Unauthorized(new { error = "Invalid credentials." });
            }

            return Ok(new
            {
                username = account.Username,
                serverCode = account.ServerCode,
                createdAt = account.CreatedAt
            });
        }

        [HttpGet("validate-code/{code}")]
        public IActionResult ValidateCode(string code)
        {
            var isValid = _authService.IsServerCodeValid(code);
            return Ok(new { valid = isValid });
        }
    }

    public class RegisterRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    public class LoginRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }
}


