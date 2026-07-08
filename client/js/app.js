const $ = (id) => document.getElementById(id);
const PRIORITY_LABEL = ['Low', 'Medium', 'High', 'Urgent'];

let state = {
  user: null,
  workspaces: [],
  currentWorkspace: null,
  channels: [],
  currentChannel: null,
  boards: [],
  currentBoard: null,
  view: 'chat',
  typingTimeout: null,
};

function initials(name) {
  return (name || '?').split(' ').map(p => p[0]).join('').slice(0, 2).toUpperCase();
}

function showToast(text) {
  const toast = $('toast');
  toast.textContent = text;
  toast.classList.add('show');
  setTimeout(() => toast.classList.remove('show'), 2600);
}

function openModal(id) { $(id).classList.add('open'); }
function closeModal(id) { $(id).classList.remove('open'); }

// ---------- Bootstrap ----------
async function bootstrap() {
  state.user = TeamSyncApi.getUser();
  if (!state.user) { window.location.href = 'index.html'; return; }

  $('meName').textContent = state.user.displayName;
  const meAvatar = $('meAvatar');
  meAvatar.textContent = initials(state.user.displayName);
  meAvatar.style.background = state.user.avatarColor;

  try {
    state.workspaces = await TeamSyncApi.getWorkspaces();
  } catch (err) {
    showToast(err.message);
    return;
  }

  if (state.workspaces.length === 0) {
    openModal('workspaceModal');
    return;
  }

  await selectWorkspace(state.workspaces[0]);
}

async function selectWorkspace(workspace) {
  if (state.currentWorkspace) await TeamSyncRealtime.disconnect();

  state.currentWorkspace = workspace;
  $('workspaceName').textContent = workspace.name;

  const [channels, boards] = await Promise.all([
    TeamSyncApi.getChannels(workspace.id),
    TeamSyncApi.getBoards(workspace.id)
  ]);
  state.channels = channels;
  state.boards = boards;
  state.currentBoard = boards[0] || null;

  renderChannelList();
  renderBoardList();

  if (channels.length > 0) await selectChannel(channels[0]);
  if (state.currentBoard) renderBoard();

  await TeamSyncRealtime.connect(workspace.id, {
    onMessage: handleIncomingMessage,
    onPresence: renderPresence,
    onTyping: handleTypingEvent,
    onTaskMoved: handleRemoteTaskMoved,
    onTaskCreated: handleRemoteTaskCreated,
    onReconnected: () => showToast('Reconnected'),
  });
}

function renderChannelList() {
  const list = $('channelList');
  list.innerHTML = '';
  state.channels.forEach(c => {
    const el = document.createElement('div');
    el.className = 'rail-item' + (state.currentChannel?.id === c.id ? ' active' : '');
    el.textContent = `# ${c.name}`;
    el.onclick = () => selectChannel(c);
    list.appendChild(el);
  });
}

function renderBoardList() {
  const list = $('boardList');
  list.innerHTML = '';
  state.boards.forEach(b => {
    const el = document.createElement('div');
    el.className = 'rail-item' + (state.currentBoard?.id === b.id ? ' active' : '');
    el.textContent = `▤ ${b.name}`;
    el.onclick = () => { state.currentBoard = b; renderBoard(); switchView('board'); };
    list.appendChild(el);
  });
}

// ---------- Chat ----------
async function selectChannel(channel) {
  state.currentChannel = channel;
  $('paneTitle').textContent = `# ${channel.name}`;
  $('messageInput').placeholder = `Message #${channel.name}`;
  renderChannelList();

  const messages = await TeamSyncApi.getMessages(channel.id);
  const area = $('chatArea');
  area.innerHTML = '';
  messages.forEach(renderMessage);
  area.scrollTop = area.scrollHeight;
}

function renderMessage(msg) {
  const area = $('chatArea');
  const el = document.createElement('div');
  el.className = 'msg' + (msg.isAiGenerated ? ' ai' : '');
  const time = new Date(msg.sentAtUtc).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  const avatarColor = msg.authorAvatarColor || '#6366F1';
  el.innerHTML = `
    <div class="avatar" style="background:${avatarColor}">${initials(msg.authorName)}</div>
    <div class="msg-body">
      <div class="msg-meta"><span class="msg-author">${msg.authorName}</span><span class="msg-time">${time}</span></div>
      <div class="msg-text"></div>
    </div>`;
  el.querySelector('.msg-text').textContent = msg.body; // textContent avoids any HTML injection
  area.appendChild(el);
  area.scrollTop = area.scrollHeight;
}

function handleIncomingMessage(msg) {
  if (msg.channelId === state.currentChannel?.id) renderMessage(msg);
}

async function sendMessage() {
  const input = $('messageInput');
  const body = input.value.trim();
  if (!body || !state.currentChannel) return;
  input.value = '';

  try {
    const dto = await TeamSyncApi.sendMessage(state.currentChannel.id, body);
    renderMessage(dto);
    TeamSyncRealtime.broadcastMessage(state.currentWorkspace.id, dto);
  } catch (err) {
    showToast(err.message);
  }
}

function handleTypingEvent(info) {
  if (info.channelId !== state.currentChannel?.id) return;
  $('typingIndicator').textContent = `${info.displayName} is typing…`;
  clearTimeout(state.typingTimeout);
  state.typingTimeout = setTimeout(() => { $('typingIndicator').textContent = ''; }, 2000);
}

// ---------- Presence ----------
function renderPresence(users) {
  const list = $('presenceList');
  list.innerHTML = '';
  if (users.length === 0) {
    list.innerHTML = '<div style="color:var(--text-muted); font-size:12.5px;">No one else online.</div>';
    return;
  }
  users.forEach(u => {
    const row = document.createElement('div');
    row.className = 'presence-row';
    row.innerHTML = `
      <div class="pulse-dot"></div>
      <div class="avatar" style="width:22px;height:22px;font-size:9.5px;background:${u.avatarColor}">${initials(u.displayName)}</div>
      <span>${u.displayName}</span>`;
    list.appendChild(row);
  });
}

// ---------- Kanban board ----------
function renderBoard() {
  const area = $('boardArea');
  area.innerHTML = '';
  if (!state.currentBoard) {
    area.innerHTML = '<div class="empty-state"><h3>No board yet</h3><p>Boards are created automatically with each workspace.</p></div>';
    return;
  }

  state.currentBoard.columns.sort((a, b) => a.order - b.order).forEach(col => {
    const colEl = document.createElement('div');
    colEl.className = 'column';
    colEl.innerHTML = `
      <div class="column-header">
        <span class="column-title">${col.name}</span>
        <span class="column-count">${col.cards.length}</span>
      </div>
      <div class="column-cards" data-column-id="${col.id}"></div>
      <button class="add-card-btn" data-column-id="${col.id}">+ Add task</button>
    `;
    area.appendChild(colEl);

    const cardsEl = colEl.querySelector('.column-cards');
    col.cards.sort((a, b) => a.order - b.order).forEach(task => cardsEl.appendChild(buildTaskCard(task)));

    cardsEl.addEventListener('dragover', (e) => { e.preventDefault(); cardsEl.classList.add('drag-over'); });
    cardsEl.addEventListener('dragleave', () => cardsEl.classList.remove('drag-over'));
    cardsEl.addEventListener('drop', (e) => onDrop(e, col.id, cardsEl));

    colEl.querySelector('.add-card-btn').onclick = () => {
      state.pendingColumnId = col.id;
      openModal('taskModal');
    };
  });
}

function buildTaskCard(task) {
  const el = document.createElement('div');
  el.className = 'task-card';
  el.draggable = true;
  el.dataset.taskId = task.id;
  const priorityLabel = PRIORITY_LABEL[task.priority] || 'Medium';
  el.innerHTML = `
    <div class="task-card-title"></div>
    <div class="task-card-footer">
      <span class="priority-pill priority-${priorityLabel}">${priorityLabel}</span>
      <button class="btn btn-ai btn-sm ai-breakdown-btn" style="padding:3px 8px; font-size:11px;">✨ Break down</button>
    </div>
  `;
  el.querySelector('.task-card-title').textContent = task.title;

  el.addEventListener('dragstart', () => { el.classList.add('dragging'); el.dataset.fromColumn = task.columnId; });
  el.addEventListener('dragend', () => el.classList.remove('dragging'));

  el.querySelector('.ai-breakdown-btn').onclick = (e) => { e.stopPropagation(); requestAiBreakdown(task); };

  return el;
}

async function onDrop(e, targetColumnId, cardsEl) {
  e.preventDefault();
  cardsEl.classList.remove('drag-over');
  const dragging = document.querySelector('.task-card.dragging');
  if (!dragging) return;

  const taskId = dragging.dataset.taskId;
  cardsEl.appendChild(dragging);
  const newOrder = Array.from(cardsEl.children).indexOf(dragging);

  try {
    await TeamSyncApi.moveTask(taskId, targetColumnId, newOrder);
    TeamSyncRealtime.broadcastTaskMoved(state.currentWorkspace.id, { taskId, targetColumnId, newOrder });
    syncLocalTaskState(taskId, targetColumnId);
  } catch (err) {
    showToast(err.message);
    renderBoard(); // revert to server truth on failure
  }
}

function syncLocalTaskState(taskId, targetColumnId) {
  for (const col of state.currentBoard.columns) {
    const idx = col.cards.findIndex(c => c.id === taskId);
    if (idx !== -1) {
      const [task] = col.cards.splice(idx, 1);
      task.columnId = targetColumnId;
      const target = state.currentBoard.columns.find(c => c.id === targetColumnId);
      target.cards.push(task);
      break;
    }
  }
}

function handleRemoteTaskMoved(payload) {
  if (!state.currentBoard) return;
  syncLocalTaskState(payload.taskId, payload.targetColumnId);
  renderBoard();
}

function handleRemoteTaskCreated(taskDto) {
  if (!state.currentBoard) return;
  const col = state.currentBoard.columns.find(c => c.id === taskDto.columnId);
  if (col) { col.cards.push(taskDto); renderBoard(); }
}

async function createTask() {
  const title = $('newTaskTitle').value.trim();
  if (!title || !state.pendingColumnId) return;
  const priority = parseInt($('newTaskPriority').value, 10);

  try {
    const task = await TeamSyncApi.createTask(state.currentBoard.id, {
      columnId: state.pendingColumnId, title, description: null, priority, assigneeUserId: null, dueDateUtc: null
    });
    const col = state.currentBoard.columns.find(c => c.id === state.pendingColumnId);
    col.cards.push(task);
    renderBoard();
    TeamSyncRealtime.broadcastTaskCreated(state.currentWorkspace.id, task);
    closeModal('taskModal');
    $('newTaskTitle').value = '';
  } catch (err) {
    showToast(err.message);
  }
}

// ---------- AI features ----------
async function requestAiSuggestReply() {
  if (!state.currentChannel) return;
  const recent = Array.from($('chatArea').querySelectorAll('.msg-text')).slice(-6).map(e => e.textContent).join('\n');
  $('aiOutput').innerHTML = '<span class="ai-loading">Thinking…</span>';
  try {
    const res = await TeamSyncApi.aiSuggest('Suggest a reply', recent, 'reply');
    $('aiOutput').textContent = res.suggestion;
  } catch (err) {
    $('aiOutput').textContent = 'AI suggestion unavailable right now.';
  }
}

async function requestAiBreakdown(task) {
  $('aiOutput').innerHTML = '<span class="ai-loading">Breaking down task…</span>';
  try {
    const res = await TeamSyncApi.aiSuggest(`Task: ${task.title}`, task.description || '', 'task-breakdown');
    $('aiOutput').textContent = res.suggestion;
  } catch (err) {
    $('aiOutput').textContent = 'AI suggestion unavailable right now.';
  }
}

// ---------- View switching ----------
function switchView(view) {
  state.view = view;
  $('chatView').style.display = view === 'chat' ? 'flex' : 'none';
  $('chatView').style.flexDirection = 'column';
  $('chatView').style.flex = '1';
  $('boardView').style.display = view === 'board' ? 'flex' : 'none';
  $('chatTabBtn').classList.toggle('active', view === 'chat');
  $('boardTabBtn').classList.toggle('active', view === 'board');
  $('paneTitle').textContent = view === 'chat'
    ? `# ${state.currentChannel?.name || ''}`
    : `▤ ${state.currentBoard?.name || ''}`;
}

// ---------- Event wiring ----------
$('sendBtn').onclick = sendMessage;
$('messageInput').addEventListener('keydown', (e) => {
  if (e.key === 'Enter') sendMessage();
  else if (state.currentChannel) TeamSyncRealtime.notifyTyping(state.currentWorkspace.id, state.currentChannel.id);
});
$('aiReplyBtn').onclick = requestAiSuggestReply;

$('chatTabBtn').onclick = () => switchView('chat');
$('boardTabBtn').onclick = () => switchView('board');

$('addChannelBtn').onclick = () => openModal('channelModal');
$('cancelChannelBtn').onclick = () => closeModal('channelModal');
$('createChannelBtn').onclick = async () => {
  const name = $('newChannelName').value.trim();
  if (!name) return;
  try {
    const channel = await TeamSyncApi.createChannel(state.currentWorkspace.id, name, false);
    state.channels.push(channel);
    renderChannelList();
    await selectChannel(channel);
    closeModal('channelModal');
    $('newChannelName').value = '';
  } catch (err) { showToast(err.message); }
};

$('cancelTaskBtn').onclick = () => closeModal('taskModal');
$('createTaskBtn').onclick = createTask;

$('cancelWorkspaceBtn').onclick = () => closeModal('workspaceModal');
$('createWorkspaceBtn').onclick = async () => {
  const name = $('newWorkspaceName').value.trim();
  if (!name) return;
  try {
    const workspace = await TeamSyncApi.createWorkspace(name, null);
    state.workspaces.push(workspace);
    closeModal('workspaceModal');
    await selectWorkspace(workspace);
  } catch (err) { showToast(err.message); }
};

$('workspacePicker').onclick = () => {
  if (state.workspaces.length <= 1) { openModal('workspaceModal'); return; }
  const idx = state.workspaces.findIndex(w => w.id === state.currentWorkspace.id);
  const next = state.workspaces[(idx + 1) % state.workspaces.length];
  selectWorkspace(next);
};

$('logoutBtn').onclick = async () => {
  await TeamSyncRealtime.disconnect();
  TeamSyncApi.clearSession();
  window.location.href = 'index.html';
};

bootstrap();
