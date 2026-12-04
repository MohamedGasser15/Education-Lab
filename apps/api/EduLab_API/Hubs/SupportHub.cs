using EduLab_Application.Common.Constants;
using EduLab_Contracts.DTOs.Support;
using EduLab_Infrastructure.DB;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Threading.Tasks;

namespace EduLab_API.Hubs
{
    /// <summary>
    /// Real-time support chat hub. Clients connect with the JWT and are grouped:
    /// - Every user joins "user-{id}"
    /// - Admins/Support agents join "agents"
    /// - Active chat windows join "conv-{conversationId}"
    /// </summary>
    [Authorize]
    public class SupportHub : Hub
    {
        private readonly ApplicationDbContext _db;

        public SupportHub(ApplicationDbContext db)
        {
            _db = db;
        }

        public override async Task OnConnectedAsync()
        {
            var userId = Context.UserIdentifier;
            if (!string.IsNullOrEmpty(userId))
                await Groups.AddToGroupAsync(Context.ConnectionId, $"user-{userId}");

            var isAgent = Context.User?.IsInRole(SD.Admin) == true ||
                          Context.User?.IsInRole(SD.Support) == true ||
                          Context.User?.HasClaim(c => (c.Type == "ViewSupport" || c.Type == "HandleSupport") &&
                                                      string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase)) == true;
            if (isAgent)
                await Groups.AddToGroupAsync(Context.ConnectionId, "agents");

            await base.OnConnectedAsync();
        }

        /// <summary>
        /// Joins the live group of a conversation after verifying conversation ownership or support agent role.
        /// </summary>
        public async Task JoinConversation(int conversationId)
        {
            var userId = Context.UserIdentifier;
            if (string.IsNullOrEmpty(userId))
                throw new HubException("Unauthorized.");

            var isAgent = Context.User?.IsInRole(SD.Admin) == true ||
                          Context.User?.IsInRole(SD.Support) == true ||
                          Context.User?.HasClaim(c => (c.Type == "ViewSupport" || c.Type == "HandleSupport") &&
                                                      string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase)) == true;

            if (!isAgent)
            {
                var conv = await _db.SupportConversations.FindAsync(conversationId);
                if (conv == null || !string.Equals(conv.UserId, userId, StringComparison.Ordinal))
                    throw new HubException("Forbidden: you do not have access to this conversation.");
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, $"conv-{conversationId}");
        }

        /// <summary>
        /// Leaves the live group of a conversation
        /// </summary>
        public Task LeaveConversation(int conversationId)
            => Groups.RemoveFromGroupAsync(Context.ConnectionId, $"conv-{conversationId}");

        #region Broadcast Helpers

        /// <summary>
        /// Broadcasts a new message to the conversation group and pushes the unread count to the other party
        /// </summary>
        public static async Task BroadcastNewMessageAsync(IHubContext<SupportHub> hub, SupportMessageDto message, string recipientGroup, int recipientUnreadCount)
        {
            await hub.Clients.Group($"conv-{message.ConversationId}").SendAsync("ReceiveMessage", message);

            if (!string.IsNullOrEmpty(recipientGroup))
                await hub.Clients.Group(recipientGroup).SendAsync("UnreadCountChanged", recipientUnreadCount);
        }

        /// <summary>
        /// Tells the agents group that the conversation list changed (new conversation, status change)
        /// </summary>
        public static Task NotifyAgentsConversationsChangedAsync(IHubContext<SupportHub> hub)
            => hub.Clients.Group("agents").SendAsync("ConversationsChanged");

        /// <summary>
        /// Tells a specific user their conversation list changed (status change, etc.)
        /// </summary>
        public static Task NotifyUserConversationsChangedAsync(IHubContext<SupportHub> hub, string userId)
            => hub.Clients.Group($"user-{userId}").SendAsync("ConversationsChanged");

        #endregion
    }
}
