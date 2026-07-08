// Central place that knows the backend's base URL and attaches the JWT to every request.
// Change API_BASE_URL once here (e.g. to your deployed Azure App Service URL) and every
// page picks it up — nothing else in the client hardcodes a host.
const TeamSyncApi = (() => {
  const API_BASE_URL = window.TEAMSYNC_API_BASE_URL || 'https://localhost:5001';

  function getToken() { return localStorage.getItem('ts_token'); }
  function getUser() {
    const raw = localStorage.getItem('ts_user');
    return raw ? JSON.parse(raw) : null;
  }
  function saveSession(token, user) {
    localStorage.setItem('ts_token', token);
    localStorage.setItem('ts_user', JSON.stringify(user));
  }
  function clearSession() {
    localStorage.removeItem('ts_token');
    localStorage.removeItem('ts_user');
  }

  async function request(path, options = {}) {
    const token = getToken();
    const headers = { 'Content-Type': 'application/json', ...(options.headers || {}) };
    if (token) headers['Authorization'] = `Bearer ${token}`;

    const res = await fetch(`${API_BASE_URL}${path}`, { ...options, headers });

    if (res.status === 401) {
      clearSession();
      window.location.href = 'index.html';
      throw new Error('Session expired. Please sign in again.');
    }

    let body = null;
    const text = await res.text();
    if (text) { try { body = JSON.parse(text); } catch { body = text; } }

    if (!res.ok) {
      const message = (body && body.error) || `Request failed (${res.status})`;
      throw new Error(message);
    }
    return body;
  }

  return {
    API_BASE_URL,
    getToken, getUser, saveSession, clearSession,

    login: (email, password) => request('/api/auth/login', { method: 'POST', body: JSON.stringify({ email, password }) }),
    register: (email, password, displayName) => request('/api/auth/register', { method: 'POST', body: JSON.stringify({ email, password, displayName }) }),

    getWorkspaces: () => request('/api/workspaces'),
    createWorkspace: (name, description) => request('/api/workspaces', { method: 'POST', body: JSON.stringify({ name, description }) }),
    inviteMember: (workspaceId, email, role) => request(`/api/workspaces/${workspaceId}/invite`, { method: 'POST', body: JSON.stringify({ email, role }) }),

    getChannels: (workspaceId) => request(`/api/workspaces/${workspaceId}/channels`),
    createChannel: (workspaceId, name, isPrivate) => request(`/api/workspaces/${workspaceId}/channels`, { method: 'POST', body: JSON.stringify({ name, isPrivate }) }),

    getMessages: (channelId) => request(`/api/channels/${channelId}/messages`),
    sendMessage: (channelId, body) => request(`/api/channels/${channelId}/messages`, { method: 'POST', body: JSON.stringify({ body }) }),

    getBoards: (workspaceId) => request(`/api/workspaces/${workspaceId}/boards`),
    createTask: (boardId, payload) => request(`/api/boards/${boardId}/tasks`, { method: 'POST', body: JSON.stringify(payload) }),
    moveTask: (taskId, targetColumnId, newOrder) => request('/api/tasks/move', { method: 'PUT', body: JSON.stringify({ taskId, targetColumnId, newOrder }) }),
    updateTask: (taskId, payload) => request(`/api/tasks/${taskId}`, { method: 'PUT', body: JSON.stringify(payload) }),
    deleteTask: (taskId) => request(`/api/tasks/${taskId}`, { method: 'DELETE' }),

    aiSuggest: (prompt, context, suggestMode) => request('/api/ai/suggest', { method: 'POST', body: JSON.stringify({ prompt, context, mode: suggestMode }) }),
  };
})();
