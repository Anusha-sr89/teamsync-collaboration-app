// Thin wrapper around the SignalR JS client. Keeps connection lifecycle (start, auto-reconnect,
// joining/leaving the workspace group) in one place so app.js only deals with event callbacks.
const TeamSyncRealtime = (() => {
  let connection = null;
  let currentWorkspaceId = null;

  function buildConnection() {
    const token = TeamSyncApi.getToken();
    return new signalR.HubConnectionBuilder()
      .withUrl(`${TeamSyncApi.API_BASE_URL}/hubs/collaboration`, {
        accessTokenFactory: () => token
      })
      .withAutomaticReconnect()
      .build();
  }

  async function connect(workspaceId, handlers) {
    connection = buildConnection();

    connection.on('MessageReceived', (msg) => handlers.onMessage && handlers.onMessage(msg));
    connection.on('PresenceUpdated', (users) => handlers.onPresence && handlers.onPresence(users));
    connection.on('UserTyping', (info) => handlers.onTyping && handlers.onTyping(info));
    connection.on('CursorMoved', (info) => handlers.onCursor && handlers.onCursor(info));
    connection.on('TaskMoved', (info) => handlers.onTaskMoved && handlers.onTaskMoved(info));
    connection.on('TaskCreated', (task) => handlers.onTaskCreated && handlers.onTaskCreated(task));

    connection.onreconnected(async () => {
      if (currentWorkspaceId) await connection.invoke('JoinWorkspace', currentWorkspaceId);
      handlers.onReconnected && handlers.onReconnected();
    });

    await connection.start();
    currentWorkspaceId = workspaceId;
    await connection.invoke('JoinWorkspace', workspaceId);
  }

  async function disconnect() {
    if (connection && currentWorkspaceId) {
      try { await connection.invoke('LeaveWorkspace', currentWorkspaceId); } catch { /* ignore */ }
    }
    if (connection) await connection.stop();
    connection = null;
    currentWorkspaceId = null;
  }

  function broadcastMessage(workspaceId, messageDto) {
    if (connection?.state === signalR.HubConnectionState.Connected)
      connection.invoke('BroadcastMessage', workspaceId, messageDto);
  }

  function notifyTyping(workspaceId, channelId) {
    if (connection?.state === signalR.HubConnectionState.Connected)
      connection.invoke('NotifyTyping', workspaceId, channelId);
  }

  function updateCursor(workspaceId, x, y) {
    if (connection?.state === signalR.HubConnectionState.Connected)
      connection.invoke('UpdateCursor', workspaceId, x, y);
  }

  function broadcastTaskMoved(workspaceId, payload) {
    if (connection?.state === signalR.HubConnectionState.Connected)
      connection.invoke('BroadcastTaskMoved', workspaceId, payload);
  }

  function broadcastTaskCreated(workspaceId, taskDto) {
    if (connection?.state === signalR.HubConnectionState.Connected)
      connection.invoke('BroadcastTaskCreated', workspaceId, taskDto);
  }

  return { connect, disconnect, broadcastMessage, notifyTyping, updateCursor, broadcastTaskMoved, broadcastTaskCreated };
})();
