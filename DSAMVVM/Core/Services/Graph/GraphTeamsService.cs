using DSAMVVM.Core.Logging;
using Microsoft.Graph;
using Microsoft.Kiota.Abstractions.Authentication;

namespace DSAMVVM.Core.Services.Graph
{
    /// <summary>
    /// Implements a Kiota token provider delegating to <see cref="IAuthenticationService"/>.
    /// </summary>
    public class InlineTokenProvider(IAuthenticationService authService, string[] scopes) : IAccessTokenProvider
    {
        public AllowedHostsValidator AllowedHostsValidator { get; } = new();

        public async Task<string> GetAuthorizationTokenAsync(Uri uri, Dictionary<string, object>? additionalAuthenticationContext = null, CancellationToken cancellationToken = default)
        {
            return await authService.GetGraphAccessTokenAsync(scopes);
        }
    }

    /// <summary>
    /// Provides Microsoft Graph client operations for sending diagnostic and formatted messages to Microsoft Teams channels.
    /// </summary>
    public abstract class GraphTeamsService
    {
        // Executes a diagnostic post to verify Entra Token routing GUIDs.
        public static async Task<bool> RunDiagnosticPostTestAsync(GraphServiceClient graphClient, string teamId, string channelId)
        {
            try
            {
                var chatMessage = new Microsoft.Graph.Models.ChatMessage
                {
                    Body = new Microsoft.Graph.Models.ItemBody
                    {
                        Content = "🧪 **Automated Diagnostic Test:** Routing GUIDs successfully extracted from Entra Token!"
                    }
                };

                await graphClient.Teams[teamId].Channels[channelId].Messages.PostAsync(chatMessage);
                return true;
            }
            catch (Microsoft.Graph.Models.ODataErrors.ODataError ex)
            {
                string errorDetails = $"GRAPH API REJECTION: {ex.Error?.Code} - {ex.Error?.Message}";
                Log.Error("GraphTeamsService", errorDetails, ex);
                return false;
            }
            catch (Exception ex)
            {
                Log.Error("GraphTeamsService", "STANDARD ERROR", ex);
                return false;
            }
        }

        /// <summary>
        /// Transmits a formatted message payload to a specified Teams channel.
        /// Failures are logged and rethrown so the caller can tell the user why the post was rejected.
        /// </summary>
        public static async Task<Microsoft.Graph.Models.ChatMessage?> PostMessageAsync(GraphServiceClient graphClient, ITeamsMessagePayload payload)
        {
            try
            {
                var chatMessage = new Microsoft.Graph.Models.ChatMessage
                {
                    Subject = payload.GetSubject(),
                    Body = new Microsoft.Graph.Models.ItemBody
                    {
                        ContentType = Microsoft.Graph.Models.BodyType.Html,
                        Content = payload.GetHtmlBody()
                    }
                };

                var createdMessage = await graphClient.Teams[payload.TeamId].Channels[payload.ChannelId].Messages.PostAsync(chatMessage);
                return createdMessage;
            }
            catch (Microsoft.Graph.Models.ODataErrors.ODataError ex)
            {
                Log.Error("GraphTeamsService", $"TEAMS POST ERROR: Graph rejected post to channel {payload.ChannelId}: [{ex.ResponseStatusCode}] {ex.Error?.Code} - {ex.Error?.Message}", ex);
                throw;
            }
            catch (Exception ex)
            {
                Log.Error("GraphTeamsService", $"TEAMS POST ERROR: Failed to post message to channel {payload.ChannelId}.", ex);
                throw;
            }
        }
    }
}
