#nullable enable

using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Yavsc.Abstract.Chat.Calls;
using Yavsc.Server.Helpers;

namespace Yavsc.Server.Hubs;

public partial class ChatHub
{
    public Task SetContactPreferences(ContactPreferences preferences)
    {
        CallUser();
        if (preferences is null)
            throw new HubException("Contact preferences are required.");
        return _calls.SetContactPreferencesAsync(Context.ConnectionId, preferences);
    }

    public Task<CallSession> InviteCall(string roomName, string callee) =>
        InviteCoreAsync(roomName, callee, CallTransports.WebRtc);

    public Task<CallSession> InviteAudioCall(string roomName, string callee) =>
        InviteCoreAsync(roomName, callee, CallTransports.WebRtc, CallDisplayMode.AudioOnly);

    public Task<CallSession> InviteLanCall(string roomName, string callee) =>
        InviteCoreAsync(roomName, callee, CallTransports.LanSrtp);

    public Task<CallSession> InviteLanAudioCall(string roomName, string callee) =>
        InviteCoreAsync(roomName, callee, CallTransports.LanSrtp, CallDisplayMode.AudioOnly);

    public Task<CallSession> InviteGroupCall(string roomName, string[] invitees) =>
        InviteGroupCoreAsync(roomName, invitees, CallDisplayMode.AudioVideo);

    public Task<CallSession> InviteGroupAudioCall(string roomName, string[] invitees) =>
        InviteGroupCoreAsync(roomName, invitees, CallDisplayMode.AudioOnly);

    private async Task<CallSession> InviteCoreAsync(string roomName, string callee, string transport,
        CallDisplayMode mode = CallDisplayMode.AudioVideo)
    {
        var caller = CallUser();
        RequireSecureLanControl(transport);
        if (string.IsNullOrWhiteSpace(roomName) || !InputValidator.ValidateRoomName(roomName) ||
            string.IsNullOrWhiteSpace(callee) || !InputValidator.ValidateUserName(callee))
            throw new HubException("Invalid call participant or room.");
        RequireCallPresence(roomName, caller, callee);
        var relayOnly = await RequiresRelayAsync(caller, callee);
        return await _calls.InviteAsync(roomName, caller, callee, Context.ConnectionId,
            _cxManager.GetConnexionIds(callee)?.Distinct().ToArray() ?? [], relayOnly, transport, mode);
    }

    private async Task<CallSession> InviteGroupCoreAsync(
        string roomName, string[] invitees, CallDisplayMode mode)
    {
        var caller = CallUser();
        if (string.IsNullOrWhiteSpace(roomName) || !InputValidator.ValidateRoomName(roomName) ||
            invitees is null || invitees.Length < 2 || invitees.Any(string.IsNullOrWhiteSpace) ||
            invitees.Any(user => !InputValidator.ValidateUserName(user)) ||
            invitees.Distinct(StringComparer.Ordinal).Count() != invitees.Length ||
            invitees.Contains(caller, StringComparer.Ordinal))
            throw new HubException("Invalid group call participants or room.");
        RequireGroupCallPresence(roomName, [caller, .. invitees]);
        var connections = invitees.ToDictionary(
            user => user,
            user => _cxManager.GetConnexionIds(user)?.Distinct().ToArray() ?? [],
            StringComparer.Ordinal);
        if (connections.Any(item => item.Value.Length == 0))
            throw new HubException("A group call participant is unavailable.");
        var relayOnly = await RequiresGroupRelayAsync([caller, .. invitees]);
        return await _calls.InviteGroupAsync(roomName, caller, Context.ConnectionId,
            connections, relayOnly, mode);
    }

    public async Task AcceptCall(Guid callId)
    {
        var user = CallUser();
        var session = await _calls.GetSessionAsync(callId, user, Context.ConnectionId);
        RequireSecureLanControl(session.Transport);
        if (session.IsGroup)
            RequireGroupCallPresence(session.RoomName,
                session.Participants
                    .Where(participant => participant.State is CallParticipantState.Invited or
                        CallParticipantState.Accepted)
                    .Select(participant => participant.UserName).ToArray());
        else
            RequireCallPresence(session.RoomName, session.Caller, session.Callee);
        var relayOnly = session.IsGroup
            ? await RequiresGroupRelayAsync(session.Participants
                .Where(participant => participant.State is CallParticipantState.Invited or
                    CallParticipantState.Accepted)
                .Select(participant => participant.UserName).ToArray())
            : await RequiresRelayAsync(session.Caller, session.Callee);
        await _calls.AcceptAsync(callId, user, Context.ConnectionId, relayOnly);
    }

    public Task DeclineCall(Guid callId) => _calls.EndAsync(callId, CallUser(), Context.ConnectionId);

    public async Task<CallMediaAccess> GetGroupCallMediaAccess(Guid callId)
    {
        var user = CallUser();
        var session = await _calls.GetSessionAsync(callId, user, Context.ConnectionId);
        if (!session.IsGroup || session.Transport != CallTransports.Sfu)
            throw new HubException("This call does not use the group media service.");
        RequireGroupCallPresence(session.RoomName,
            session.Participants
                .Where(participant => participant.State == CallParticipantState.Accepted)
                .Select(participant => participant.UserName).ToArray());
        var acceptedUsers = session.Participants
            .Where(participant => participant.State == CallParticipantState.Accepted)
            .Select(participant => participant.UserName)
            .ToArray();
        if (!session.RelayOnly && await RequiresGroupRelayAsync(acceptedUsers))
        {
            await _calls.EndForUserAsync(user, "privacy-changed");
            throw new HubException(
                "Call ended because the IP privacy policy changed. Start a new call.");
        }
        return await _calls.GetGroupMediaAccessAsync(callId, user, Context.ConnectionId);
    }

    public Task EndCall(Guid callId) => _calls.EndAsync(callId, CallUser(), Context.ConnectionId);

    public async Task SendCallSignal(Guid callId, CallSignal signal)
    {
        var user = CallUser();
        var session = await _calls.GetSessionAsync(callId, user, Context.ConnectionId);
        RequireSecureLanControl(session.Transport);
        bool relayRequired;
        if (session.IsGroup)
        {
            RequireGroupCallPresence(session.RoomName,
                session.Participants
                    .Where(participant => participant.State is CallParticipantState.Invited or
                        CallParticipantState.Accepted)
                    .Select(participant => participant.UserName).ToArray());
            relayRequired = await RequiresGroupRelayAsync(
                session.Participants
                    .Where(participant => participant.State is CallParticipantState.Invited or
                        CallParticipantState.Accepted)
                    .Select(participant => participant.UserName).ToArray());
        }
        else
        {
            RequireCallPresence(session.RoomName, session.Caller, session.Callee);
            relayRequired = await RequiresRelayAsync(session.Caller, session.Callee);
        }
        if (!session.RelayOnly && relayRequired)
        {
            await _calls.EndForUserAsync(user, "privacy-changed");
            throw new HubException("Call ended because the IP privacy policy changed. Start a new call.");
        }
        await _calls.SignalAsync(callId, user, Context.ConnectionId, signal);
    }

    private string CallUser()
    {
        var user = Context.User?.GetUserName();
        if (string.IsNullOrWhiteSpace(user) || _cxManager.GetUserName(Context.ConnectionId) != user)
            throw new HubException("An authenticated chat connection is required.");
        return user;
    }

    private void RequireSecureLanControl(string transport)
    {
        if (transport == CallTransports.LanSrtp && Context.GetHttpContext()?.Request.IsHttps != true)
            throw new HubException("LAN calls require HTTPS signaling to protect SRTP keys.");
    }

    private void RequireCallPresence(string room, string caller, string callee)
    {
        if (!_cxManager.IsConnected(caller) || !_cxManager.IsConnected(callee) ||
            !_cxManager.IsPresent(room, caller) || !_cxManager.IsPresent(room, callee))
            throw new HubException("Both call participants must be present in the chat room.");
    }

    private void RequireGroupCallPresence(string room, string[] users)
    {
        if (users.Any(user => !_cxManager.IsConnected(user) || !_cxManager.IsPresent(room, user)))
            throw new HubException("All group call participants must be present in the chat room.");
    }

    private async Task<bool> RequiresGroupRelayAsync(string[] users)
    {
        var accounts = await _dbContext.Users.AsNoTracking()
            .Where(u => users.Contains(u.UserName))
            .Select(u => new { u.Id, u.UserName, u.HideIpAddressInCalls })
            .ToArrayAsync(Context.ConnectionAborted);
        if (accounts.Length != users.Length)
            throw new HubException("Group call participants are unavailable.");
        var ids = accounts.Select(u => u.Id).ToArray();
        if (await _dbContext.BlackListed.AnyAsync(
            b => ids.Contains(b.OwnerId) && ids.Contains(b.UserId) &&
                 b.OwnerId != b.UserId, Context.ConnectionAborted))
            throw new HubException("Calls between these participants are not allowed.");
        return accounts.Any(account => account.HideIpAddressInCalls);
    }

    private async Task<bool> RequiresRelayAsync(string caller, string callee)
    {
        var users = await _dbContext.Users.AsNoTracking()
            .Where(u => u.UserName == caller || u.UserName == callee)
            .Select(u => new { u.Id, u.HideIpAddressInCalls }).ToArrayAsync(Context.ConnectionAborted);
        if (users.Length != 2)
            throw new HubException("Call participants are unavailable.");
        var ids = users.Select(u => u.Id).ToArray();
        if (await _dbContext.BlackListed.AnyAsync(
            b => ids.Contains(b.OwnerId) && ids.Contains(b.UserId), Context.ConnectionAborted))
            throw new HubException("Calls between these participants are not allowed.");
        return users.Any(u => u.HideIpAddressInCalls);
    }
}
