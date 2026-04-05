using DefendrAntiCheatBackend.Services;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;

namespace DefendrAntiCheatBackend.Controllers
{
    [ApiController]
    [Route("api/scoreboard")]
    public class ScoreboardController : ControllerBase
    {
        private readonly ScoreboardService _scoreboardService;

        public ScoreboardController(ScoreboardService scoreboardService)
        {
            _scoreboardService = scoreboardService;
        }

        [HttpGet("snapshot/{serverCode}")]
        public IActionResult GetSnapshot(string serverCode)
        {
            var snapshot = _scoreboardService.GetSnapshot(serverCode);
            if (snapshot == null)
            {
                return NotFound(new { error = "Server code not found or no active game." });
            }
            return Ok(snapshot);
        }

        [HttpGet("item-images")]
        public IActionResult GetItemImages()
        {
            var itemImages = DefendrAntiCheatBackend.Server.ItemImageLoader.GetItemImagesResponse();
            return Ok(itemImages);
        }

        [HttpGet("team-summary/{serverCode}")]
        public IActionResult GetTeamSummary(string serverCode)
        {
            var summary = _scoreboardService.GetTeamSummary(serverCode);
            if (summary == null)
            {
                return NotFound(new { error = "Server code not found." });
            }
            return Ok(summary);
        }

        [HttpPost("player-update/{serverCode}")]
        public IActionResult PostPlayerUpdate(string serverCode, [FromBody] Dictionary<string, object> payload)
        {
            if (payload == null)
            {
                return BadRequest(new { error = "Payload is required." });
            }

            // Validate server_code in payload
            var payloadCode = payload.GetValueOrDefault("server_code")?.ToString();
            if (string.IsNullOrEmpty(payloadCode) || !string.Equals(payloadCode, serverCode, StringComparison.OrdinalIgnoreCase))
            {
                return Unauthorized(new { error = "Invalid server code." });
            }

            _scoreboardService.IngestPlayerUpdate(serverCode, payload);
            return Ok(new { status = "ok" });
        }
    }
}

