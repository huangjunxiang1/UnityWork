const $ = id => document.getElementById(id);
const el = (tag, cls, text) => {
    const node = document.createElement(tag);
    if (cls)
        node.className = cls;
    if (text !== undefined)
        node.textContent = text;
    return node;
};
const wrap = (cls, ...children) => { const node = el('div', cls); node.append(...children.filter(Boolean)); return node; };
const glyphs = {
    task: 'M5 4h14v16H5z M9 9h6 M9 14h4',
    settings: 'M3 7h5m4 0h9M3 17h10m4 0h4M8 5h4v4H8zM13 15h4v4h-4z',
    server: 'M3 4h18v6H3zM3 14h18v6H3zM7 7h1M7 17h1',
    folder: 'M3 6h7l2 2h9v11H3z',
    save: 'M4 4h13l3 3v13H4z M8 4v6h8V4 M8 20v-6h8v6',
    run: 'M7 4l13 8-13 8z',
    refresh: 'M20 10a8 8 0 1 0-1 7M20 4v6h-6',
    user: 'M16 8a4 4 0 1 1-8 0 4 4 0 1 1 8 0M4 21a8 7 0 0 1 16 0'
};
function icon(name) {
    const ns = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    const path = document.createElementNS(ns, 'path');
    path.setAttribute('d', glyphs[name]);
    svg.append(path);
    return svg;
}
const button = (label, fn, cls = '', title = '') => {
    const node = el('button', cls, label);
    node.type = 'button';
    node.title = title || label;
    node.onclick = () => Promise.resolve().then(fn).catch(error => notice(error.message, true));
    return node;
};
function select(label, choices, value, change) {
    const node = el('select');
    node.ariaLabel = label;
    for (const [key, name] of choices)
        node.add(new Option(name, key));
    node.value = value;
    node.onchange = () => change(node.value);
    return node;
}
const uid = () => {
    const bytes = crypto.getRandomValues(new Uint8Array(16));
    bytes[6] = (bytes[6] & 15) | 64;
    bytes[8] = (bytes[8] & 63) | 128;
    return Array.from(bytes, (v, i) => ([4, 6, 8, 10].includes(i) ? '-' : '') + v.toString(16).padStart(2, '0')).join('');
};
let currentUser = null;
let groups = [], revision = '', current = '', dirty = false, saving = null;
let savedGroups = [];
const newTypeDefaults = new WeakMap();
let activity = { jobs: [], logs: [] }, open = new Set(), clearBefore = '', timer = 0, polling = false, generation = 0;
const parameterPanels = new WeakMap();
let copiedParameters = null;
const runDrafts = new WeakMap();
const visitedTasks = new Set();
const typeCatalogs = new Map();
const pendingProjectQueries = new Map(), submittingProjectQueries = new WeakSet();
let displayedSingleKey = '';
function notice(message, error = false) {
    $('toast').textContent = message;
    $('toast').className = error ? 'error' : '';
    $('toast').hidden = false;
    clearTimeout(timer);
    timer = setTimeout(() => { $('toast').hidden = true; }, 5000);
}
function changed() { dirty = true; $('save').textContent = '保存配置 ·'; }
async function api(path, method = 'GET', data, signal) {
    const r = await fetch('/api/' + path, { method, signal, credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-RPC-Web': '1' },
        body: data === undefined ? undefined : JSON.stringify(data) });
    if (!r.ok) {
        const problem = await r.json().catch(() => ({}));
        if (r.status === 401 && path !== 'login' && !$('desk').hidden) {
            await showLogin();
        }
        throw Error(problem.error || (r.status === 429 ? '操作过于频繁，请稍后再试。' : '请求失败 (' + r.status + ')'));
    }
    return r.status === 204 ? null : r.json();
}
async function showLogin() {
    generation++;
    if ($('logDialog').open) $('logDialog').close();
    currentUser = null;
    $('viewTabs').hidden = true;
    $('accountsPage').hidden = true;
    $('accountList').replaceChildren();
    $('desk').hidden = true;
    $('dialog').close();
    $('auth').hidden = false;
    groups = [];
    savedGroups = [];
    typeCatalogs.clear();
    pendingProjectQueries.clear();
    displayedSingleKey = '';
    activity = { jobs: [], logs: [] };
    revision = '';
    dirty = false;
    copiedParameters = null;
    open.clear();
    visitedTasks.clear();
    for (const key of ['tasks', 'taskTabs', 'logs', 'groupTabs', 'groupTools', 'modalBody'])
        $(key).replaceChildren();
    delete $('logs').dataset.key;
    clearBefore = '';
    const state = await api('session');
    if (state.authenticated) {
        await enter(state.user);
        return;
    }
    $('password').value = '';
    $('authMessage').classList.remove('error');
    $('authMessage').textContent = '';
}
$('authForm').onsubmit = e => { e.preventDefault(); login(false); };
$('guestLogin').onclick = () => login(true);
async function login(guest) {
    if ($('authButton').disabled) return;
    $('authButton').disabled = $('guestLogin').disabled = true;
    try {
        if (guest) await api('guest', 'POST');
        else await api('login', 'POST', { username: $('username').value, password: $('password').value });
        $('password').value = '';
        await showLogin();
    }
    catch (err) {
        $('authMessage').classList.add('error');
        $('authMessage').textContent = err.message;
    }
    finally {
        $('authButton').disabled = $('guestLogin').disabled = false;
    }
}
let serverDefaults;
async function enter(user) {
    currentUser = user;
    const w = await api('workspace');
    serverDefaults = { host: w.defaultHost, port: w.defaultPort };
    groups = w.groups;
    savedGroups = structuredClone(groups);
    revision = w.revision;
    dirty = false;
    current = groups.find(g => g.id === sessionStorage.getItem('rpc-group'))?.id || groups[0]?.id || '';
    $('who').replaceChildren(icon('user'), user.username);
    $('viewTabs').hidden = !user.isAdmin;
    setPage(false);
    $('auth').hidden = true;
    $('desk').hidden = false;
    $('save').textContent = '保存配置';
    render();
    await poll();
}
function selectedType(types, id) {
    if (!types) return null;
    const exact = types.find(type => type.id === id);
    if (exact) return exact;
    const legacy = types.filter(type => type.id.split(',')[0] === id);
    return legacy.length === 1 ? legacy[0] : null;
}

function sameField(a, b) {
    return a.name === b.name && (a.kind === b.kind ||
        ['True', 'False'].includes(a.kind) && ['True', 'False'].includes(b.kind));
}
function applyType(t, type, enableNew) {
    const fields = type.fields.map(f => {
        const previous = t.fields.find(old => old.name === f.name);
        if (previous && sameField(previous, f)) {
            const field = {...f, enabled: previous.enabled, text: previous.text};
            if (previous.backendOnly && t.argumentType === type.id) field.backendOnly = true;
            if (f.enumValues && !previous.enabled && !Object.hasOwn(f.enumValues, field.text)) field.text = f.text;
            return field;
        }
        if (previous?.kind === 'Number' && f.enumValues) {
            const member = Object.keys(f.enumValues).find(name => f.enumValues[name] === previous.text);
            if (member !== undefined) return {...f, enabled: previous.enabled, text: member};
        }
        return {...f, enabled: enableNew};
    });
    if (t.argumentType === type.id && JSON.stringify(fields) === JSON.stringify(t.fields)) return false;
    t.argumentType = type.id;
    t.fields = fields;
    changed();
    return true;
}

function activeTargets(t) {
    return t.servers.flatMap(server => server.projects
        .filter(project => !t.singleProjectId || project.id === t.singleProjectId)
        .map(project => ({server, project})));
}
function configuredTargets(t) {
    return activeTargets(t).filter(({project}) => project.path?.trim());
}
function endpointOf(s) {
    try {
        const target = address(s);
        return new URL(target.includes('://') ? target : 'http://' + target).href;
    } catch { return ''; }
}
function typeCatalogKey(t) {
    return JSON.stringify(configuredTargets(t).map(({server, project}) => [project.id, endpointOf(server), project.path]));
}
function catalogFor(t) {
    const catalog = t && typeCatalogs.get(t.id);
    return catalog && catalog.key === typeCatalogKey(t) ? catalog : null;
}
function setChoices(control, choices, value) {
    const key = JSON.stringify(choices);
    if (control.dataset.choices !== key) {
        control.replaceChildren(...choices.map(([id, name]) => new Option(name, id)));
        control.dataset.choices = key;
    }
    if (control.value !== value) control.value = value;
}

async function queryTypes(t) {
    const seq = generation;
    const state = {key: typeCatalogKey(t), types: catalogFor(t)?.types, loading: '', error: ''};
    typeCatalogs.set(t.id, state);
    const current = () => seq === generation && catalogFor(t) === state;
    const errors = [];
    let empty = false;
    try {
        for (const {server, project} of configuredTargets(t)) {
            if (activity.jobs.some(j => !j.done && j.project === project.id)) continue;
            state.loading = project.id;
            paint();
            let types;
            try {
                types = await api('projects/' + project.id + '/types', 'POST', { revision });
            } catch (e) {
                if (!current()) return false;
                errors.push(server.name + ' / ' + project.name + '：' + e.message);
                continue;
            }
            if (!current()) return false;
            if (!types.length) { empty = true; continue; }
            state.types = types;
            const selected = selectedType(types, t.argumentType);
            if (selected && applyType(t, selected, false)) render();
            return true;
        }
        if (errors.length) state.error = errors.join('；');
        else if (empty) state.types = [];
        else state.error = '当前没有可查询参数定义的空闲工程。';
        return current();
    } finally {
        state.loading = '';
        if (seq === generation) paint();
    }
}

function typeControls(t, parameterToggle) {
    const picker = select('参数类型', [], '', value => {
        if (!value) {
            t.argumentType = '';
            t.fields = [];
            changed();
            render();
            return;
        }
        const types = catalogFor(t)?.types || [];
        const type = types.find(x => x.id === value);
        if (type && applyType(t, type, true)) render();
    });
    picker.disabled = !currentUser.canEdit;
    const message = el('span', 'hint');
    const row = wrap('type-row', parameterToggle, picker, message);
    row.dataset.typePicker = t.id;
    row.updateOptions = () => {
        const catalog = catalogFor(t);
        const types = catalog?.types;
        const options = (types || []).map(type => [type.id,
            types.some(other => other.id !== type.id && other.name === type.name) ? type.id : type.name]);
        const match = selectedType(types, t.argumentType);
        if (t.argumentType && !match)
            options.unshift([t.argumentType, t.argumentType.split(',')[0] + (types ? '（此工程未提供）' : '')]);
        setChoices(picker, [['', '选择具体类型'], ...options], match?.id || t.argumentType);
        picker.title = t.singleProjectId ? '点击「刷新」更新可选类型' : '点击「刷新全部」更新可选类型';
        message.textContent = catalog?.loading ? '正在查询类型…' :
            catalog?.error || (types && !types.length ? '未从工程实例中找到具体的 RPC 参数类型。' : '');
        message.className = catalog?.error ? 'hint error' : 'hint';
    };
    return row;
}

function toggleParameterPanel(t, panel) {
    if (parameterPanels.get(t) === panel) parameterPanels.delete(t);
    else parameterPanels.set(t, panel);
    render();
    $(panel === 'task' ? 'taskParams' : 'serviceParams')?.focus({preventScroll: true});
}

function editableTaskFields(t) {
    if (currentUser.canEdit) return t.fields;
    if (!runDrafts.has(t)) runDrafts.set(t, t.fields.map(f => ({...f})));
    return runDrafts.get(t);
}

function savedTask(t) {
    for (const g of savedGroups) {
        const found = g.tasks.find(task => task.id === t.id);
        if (found) return found;
    }
}

function hasSavedFields(t, saved) {
    return saved && saved.argumentType === t.argumentType && saved.fields.length === t.fields.length &&
        t.fields.every((f, i) => sameField(f, saved.fields[i]));
}

function explicitBaseline(t) {
    const saved = savedTask(t);
    if (hasSavedFields(t, saved)) return saved.fields;
    if (!newTypeDefaults.has(t.fields)) newTypeDefaults.set(t.fields, structuredClone(t.fields));
    return newTypeDefaults.get(t.fields);
}

function explicitChanged() {
    const undo = $('undoExplicit');
    undo.update();
    if (currentUser.canEdit) {
        if (undo.hidden) updateSaveState();
        else changed();
    }
}

function copyParameters(fields) {
    copiedParameters = fields.map(({name, kind, enabled, text}) => ({name, kind, enabled, text}));
    notice('已复制 ' + copiedParameters.length + ' 个参数');
}

function pasteParameters(targets, apply, fieldOf = field => field) {
    if (!copiedParameters) { notice('请先复制参数。', true); return false; }
    let matched = 0;
    for (const target of targets) {
        const field = fieldOf(target);
        const source = copiedParameters.find(f => sameField(f, field) &&
            (!field.enumValues || Object.hasOwn(field.enumValues, f.text)));
        if (source) { apply(target, source); matched++; }
    }
    notice(matched ? '已粘贴 ' + matched + ' 个参数' : '当前列表没有名称和类型匹配的参数。', !matched);
    return matched > 0;
}

function taskParameterBar(t) {
    const expanded = parameterPanels.get(t) === 'task';
    const control = button((expanded ? '▾ ' : '▸ ') + '参数', () => toggleParameterPanel(t, 'task'), 'fold');
    control.id = 'taskParams';
    control.setAttribute('aria-expanded', String(expanded));
    control.setAttribute('aria-controls', 'taskFields');
    const bar = wrap('parameter-bar task-param-bar', typeControls(t, control));
    if (expanded) {
        const fields = editableTaskFields(t);
        const undo = button('撤销修改', () => {
            const base = explicitBaseline(t);
            fields.forEach((f, i) => { f.text = base[i].text; f.enabled = base[i].enabled; });
            if (currentUser.canEdit) updateSaveState();
            render();
        }, 'mini');
        undo.id = 'undoExplicit';
        undo.update = () => {
            const base = explicitBaseline(t);
            undo.hidden = !fields.some((f, i) => f.text !== base[i].text || f.enabled !== base[i].enabled);
        };
        undo.update();
        bar.append(wrap('parameter-tools', !currentUser.canEdit && el('small', 'hint', '仅本页生效'), undo,
            button('复制参数', () => copyParameters(fields), 'mini'), button('粘贴参数', () => {
            if (!pasteParameters(fields, (field, source) => {
                field.text = source.text;
                field.enabled = source.enabled;
            })) return;
            if (currentUser.canEdit) updateSaveState();
            render();
        }, 'mini')));
    }
    return bar;
}

function parseAddress(value) {
    if (!/^(?:https?:\/\/)?(?:\[[\da-f:.]+\]|[^:/?#@\s]+):\d{1,5}$/i.test(value.trim()))
        throw Error('地址格式为 主机:端口。');
    const url = new URL(value.includes('://') ? value : 'http://' + value);
    const port = Number(value.match(/:(\d+)$/)[1]);
    if (!port || port > 65535)
        throw Error('端口必须在 1–65535 之间。');
    return { host: url.hostname.replace(/^\[|\]$/g, ''), port, scheme: url.protocol.slice(0, -1) };
}
function address(s) { return (s.scheme === 'https' ? 'https://' : '') + (s.host.includes(':') ? '[' + s.host.replace(/^\[|\]$/g, '') + ']' : s.host) + ':' + s.port; }
function updateSaveState() {
    dirty = JSON.stringify(groups) !== JSON.stringify(savedGroups);
    $('save').textContent = dirty ? '保存配置 ·' : '保存配置';
}
async function save() {
    if (saving) {
        await saving;
        if (dirty)
            return save();
        return;
    }
    if (!dirty)
        return;
    const submitted = structuredClone(groups), seq = generation;
    saving = api('workspace', 'PUT', { revision, groups: submitted }).then(result => {
        if (seq !== generation) return;
        revision = result.revision;
        savedGroups = submitted;
        if (!currentUser.isAdmin && submitted.some(g => !g.tasks.length)) {
            savedGroups = submitted.filter(g => g.tasks.length);
            groups = groups.filter(g => g.tasks.length || savedGroups.some(saved => saved.id === g.id));
            if (!group()) current = groups[0]?.id || '';
            render();
        }
        updateSaveState();
        $('undoExplicit')?.update();
    });
    try {
        await saving;
    }
    finally {
        saving = null;
    }
}
$('save').onclick = () => save().then(() => notice('配置已保存到 config.json')).catch(e => notice(e.message, true));
function hasUnsavedChanges() {
    return dirty;
}
$('logout').onclick = async () => { if (hasUnsavedChanges() && !window.confirm('放弃未保存的修改并退出？'))
    return; try {
    await api('logout', 'POST');
    await showLogin();
}
catch (e) {
    notice(e.message, true);
} };
window.addEventListener('beforeunload', e => { if (hasUnsavedChanges()) {
    e.preventDefault();
    e.returnValue = '';
} });
function dialog(title, fields, submit, confirm = '确定') {
    $('modalTitle').textContent = title;
    $('modalError').textContent = '';
    $('confirm').textContent = confirm;
    $('modalBody').replaceChildren();
    const controls = fields.map(([name, value, secret, choices]) => {
        const lab = el('label', '', name);
        const n = el(choices ? 'select' : 'input');
        if (choices) {
            for (const [id, label] of choices) n.add(new Option(label, id));
        } else {
            n.type = secret ? 'password' : 'text';
            n.autocomplete = secret ? 'new-password' : 'off';
        }
        n.required = true;
        n.value = value || '';
        lab.append(n);
        $('modalBody').append(lab);
        return n;
    });
    $('modalForm').onsubmit = async (e) => {
        e.preventDefault();
        $('confirm').disabled = true;
        try {
            await submit(...controls.map(n => n.value));
            $('dialog').close();
        }
        catch (err) {
            $('modalError').textContent = err.message;
        }
        finally {
            $('confirm').disabled = false;
        }
    };
    $('dialog').showModal();
    controls[0]?.focus();
    return controls;
}
$('dialog').addEventListener('close', () => {
    if (!$('dialog').open) { $('modalBody').replaceChildren(); $('modalForm').onsubmit = null; }
});
$('cancel').onclick = () => $('dialog').close();

const roles = [['Runner', '执行'], ['Operator', '配置执行']];
let permissionGroups = [];
function setPage(accounts) {
    $('workspacePage').hidden = accounts;
    $('accountsPage').hidden = !accounts;
    $('groups').hidden = accounts;
    $('save').hidden = accounts || !currentUser?.canEdit;
    $('workTab').setAttribute('aria-pressed', String(!accounts));
    $('accountsTab').setAttribute('aria-pressed', String(accounts));
}
$('workTab').onclick = () => setPage(false);
$('accountsTab').onclick = () => {
    if (!currentUser?.isAdmin) return;
    setPage(true);
    $('accountList').replaceChildren();
    $('addAccount').disabled = true;
    loadAccounts().catch(e => notice(e.message, true));
};
function checkbox(label, checked) {
    const box = el('input');
    box.type = 'checkbox';
    box.checked = checked;
    box.ariaLabel = label;
    const row = el('label', 'check-option');
    row.append(box, document.createTextNode(label));
    return { row, box };
}

function groupOptions(groupIds = [], taskIds = []) {
    const field = el('fieldset', 'group-permissions');
    field.append(el('legend', '', '可见工程组和任务组'));
    const options = permissionGroups.map(g => {
        const parent = checkbox(g.name, groupIds.includes(g.id));
        const tasks = g.tasks.map(t => ({id: t.id, ...checkbox(t.name, taskIds.includes(t.id))}));
        const sync = () => tasks.forEach(t => { t.box.disabled = !parent.box.checked; });
        parent.box.onchange = sync;
        sync();
        field.append(wrap('permission-group', parent.row, wrap('permission-tasks', ...tasks.map(t => t.row))));
        return {id: g.id, box: parent.box, tasks};
    });
    if (!options.length) field.append(el('span', 'hint', '暂无工程组'));
    function selected() {
        const parents = options.filter(o => o.box.checked);
        return {groupIds: parents.map(o => o.id), taskIds: parents.flatMap(o => o.tasks.filter(t => t.box.checked).map(t => t.id))};
    }
    return {field, selected};
}

$('addAccount').onclick = () => {
    const scope = groupOptions();
    dialog('添加账号', [['账号', ''], ['密码', '', true], ['操作权限', 'Runner', false, roles]], async (username, password, role) => {
        await api('accounts', 'POST', {username, password, role, ...scope.selected()});
        await loadAccounts();
    });
    $('modalBody').append(scope.field);
};

async function loadAccounts() {
    const seq = generation;
    const [list, available] = await Promise.all([api('accounts'), api('accounts/groups')]);
    if (seq !== generation || $('accountsPage').hidden) return;
    permissionGroups = available;
    $('addAccount').disabled = false;
    const existing = new Map([...$('accountList').rows].map(r => [r.dataset.account, r]));
    const rows = list.map(user => {
        const version = JSON.stringify([user.revision, available]);
        const previous = existing.get(user.id);
        if (previous?.dataset.version === version) return previous;
        const own = user.id === currentUser.id;
        const fixed = own || user.isGuest || user.username === 'admin';
        const roleLabel = roles.find(([id]) => id === user.role)[1];
        const path = 'accounts/' + user.id;
        const actions = wrap('actions');
        const roleCell = el('td'), scopeCell = el('td');
        if (user.isAdmin) {
            roleCell.textContent = roleLabel;
            scopeCell.textContent = '全部工程组和任务组';
        } else {
            const scope = groupOptions(user.groupIds, user.taskIds);
            const role = select('操作权限 · ' + user.username, roles, user.role, () => update());
            const commit = button('保存权限', async () => {
                commit.disabled = role.disabled = scope.field.disabled = true;
                try {
                    await api(path + '/role', 'PUT', {role: role.value, ...scope.selected(), revision: user.revision});
                    await loadAccounts();
                    notice('账号权限已保存');
                } finally {
                    commit.disabled = scope.field.disabled = false;
                    role.disabled = user.isGuest;
                }
            });
            function update() {
                commit.hidden = role.value === user.role && JSON.stringify(scope.selected()) === savedScope;
            }
            const savedScope = JSON.stringify(scope.selected());
            role.disabled = user.isGuest;
            commit.hidden = true;
            scope.field.onchange = update;
            roleCell.append(role);
            scopeCell.append(scope.field);
            actions.append(commit);
        }
        if (!user.isGuest) actions.append(button('修改密码', () => dialog('修改密码 · ' + user.username, [['新密码', '', true]], async password => {
            await api(path + '/password', 'PUT', {password});
            if (own) { await showLogin(); notice('密码已更新，请重新登录。'); }
        })));
        if (!fixed) actions.append(button('删除', () => dialog('删除账号“' + user.username + '”？', [], async () => {
            await api(path, 'DELETE');
            await loadAccounts();
        }, '删除')));
        const row = el('tr'), cell = el('td');
        cell.append(actions);
        row.dataset.account = user.id;
        row.dataset.version = version;
        row.append(el('td', '', user.username), roleCell, scopeCell, cell);
        return row;
    });
    $('accountList').replaceChildren(...rows);
}
function add(label, fn) { dialog('添加' + label, [[label + '名称', '']], name => { if (!name.trim())
    throw Error('请填写名称。'); fn(name.trim()); changed(); render(); }, '添加'); }
function actions(item, list, kind, onRemove, extra = []) {
    if (!currentUser.canEdit) return null;
    const deleteLabel = kind === '任务组' ? '删除任务组' : '删除';
    const remove = button(deleteLabel, () => dialog('删除“' + item.name + '”？', [], () => {
        const index = list.indexOf(item);
        if (index < 0) return;
        list.splice(index, 1);
        onRemove?.();
        changed();
        render();
    }, '删除'), 'mini', deleteLabel + ' ' + item.name);
    const move = step => { const i = list.indexOf(item), j = i + step; if (j < 0 || j >= list.length)
        return; [list[i], list[j]] = [list[j], list[i]]; changed(); render(); };
    const up = button('↑', () => move(-1), '', '上移 ' + item.name), down = button('↓', () => move(1), '', '下移 ' + item.name);
    up.disabled = list[0] === item;
    down.disabled = list.at(-1) === item;
    const options = wrap('actions', up, down, button('改名', () => dialog('重命名', [['名称', item.name]], v => {
        if (!v.trim())
            throw Error('请填写名称。');
        item.name = v.trim();
        changed();
        render();
    })), remove, ...extra);
    return actionMenu(item.id + '-actions', kind + '操作 · ' + item.name, options);
}
function actionMenu(key, label, options) {
    options.id = key;
    options.hidden = !open.has(key);
    const more = button('⚙', () => {
        options.hidden = !options.hidden;
        if (options.hidden) open.delete(key); else open.add(key);
        more.setAttribute('aria-expanded', String(!options.hidden));
    }, 'mini more', label);
    more.setAttribute('aria-label', label);
    more.setAttribute('aria-controls', key);
    more.setAttribute('aria-expanded', String(!options.hidden));
    return wrap('item-actions', more, options);
}
const group = () => groups.find(g => g.id === current);
function setGroup(id) { current = id; sessionStorage.setItem('rpc-group', id); render(); }
const newProject = name => ({ id: uid(), name, path: '', methods: '' });
const newServer = name => ({ id: uid(), name, scheme: 'http', ...serverDefaults, projects: [] });
function newTask(name) {
    return { id: uid(), name, argumentType: '', fields: [], methods: '', servers: [] };
}
function status(id, scope) { const n = el('span', 'badge'); n.dataset.status = id; n.dataset.scope = scope; return n; }
function render() {
    const g = group();
    $('addTask').hidden = !g || !currentUser.canEdit;
    const addGroup = currentUser.isAdmin && button('添加工程组', () => add('工程组', name => {
        const created = { id: uid(), name, tasks: [] };
        groups.push(created);
        current = created.id;
        sessionStorage.setItem('rpc-group', current);
    }), 'mini');
    const controls = g ? actions(g, groups, '工程组', () => {
        current = groups[0]?.id || '';
        sessionStorage.setItem('rpc-group', current);
    }, [addGroup]) : addGroup && actionMenu('group-actions', '工程组操作', wrap('actions', addGroup));
    $('groupTools').replaceChildren();
    $('groupTabs').replaceChildren();
    for (const item of groups) {
        const tab = button(item.name, () => setGroup(item.id), '', item.name);
        tab.prepend(icon('folder'));
        tab.setAttribute('aria-current', item.id === current);
        tab.append(status(item.id, 'group'));
        $('groupTabs').append(wrap('tab', tab));
    }
    if (controls) $('groupTools').append(controls);
    renderTasks(g);
    const value = $('groupFilter').value;
    $('groupFilter').replaceChildren(new Option('全部工程组', ''), ...groups.map(x => new Option(x.name, x.id)));
    $('groupFilter').value = groups.some(g => g.id === value) ? value : '';
    paint();
}
$('addTask').onclick = () => add('任务', name => {
    const g = group(), task = newTask(name);
    g.tasks.push(task);
    sessionStorage.setItem('rpc-task-' + g.id, task.id);
});

function renderTasks(g) {
    const tabs = $('taskTabs'), panel = $('tasks');
    const previous = tabs.querySelector('[aria-selected=true]')?.id, scroll = tabs.scrollTop;
    tabs.replaceChildren();
    panel.replaceChildren();
    panel.removeAttribute('aria-labelledby');
    if (!g?.tasks.length) {
        displayedSingleKey = '';
        panel.append(el('p', 'empty', g ? '此组暂无任务。' : '暂无工程组。'));
        return;
    }
    const key = 'rpc-task-' + g.id;
    const active = g.tasks.find(t => t.id === sessionStorage.getItem(key)) || g.tasks[0];
    sessionStorage.setItem(key, active.id);
    function activate(task) {
        sessionStorage.setItem(key, task.id);
        render();
        $('task-tab-' + task.id).focus({preventScroll: true});
    }
    for (const [index, task] of g.tasks.entries()) {
        const tab = button('', () => activate(task), 'task-tab', task.name);
        tab.id = 'task-tab-' + task.id;
        tab.setAttribute('role', 'tab');
        tab.setAttribute('aria-selected', String(task === active));
        tab.setAttribute('aria-controls', 'tasks');
        tab.tabIndex = task === active ? 0 : -1;
        tab.append(icon('task'), el('span', 'task-label', task.name), status(task.id, 'task'));
        tab.onkeydown = e => {
            const last = g.tasks.length - 1;
            const next = {ArrowUp: index ? index - 1 : last, ArrowDown: index === last ? 0 : index + 1, Home: 0, End: last}[e.key];
            if (next !== undefined) { e.preventDefault(); activate(g.tasks[next]); }
        };
        tabs.append(tab);
    }
    if (!visitedTasks.has(active.id)) {
        visitedTasks.add(active.id);
        parameterPanels.set(active, 'task');
        for (const s of active.servers) open.add(s.id);
    }
    panel.setAttribute('aria-labelledby', 'task-tab-' + active.id);
    panel.append(taskView(g, active));
    tabs.scrollTop = scroll;
    const selectedTab = $('task-tab-' + active.id);
    if (selectedTab.id !== previous) {
        const item = selectedTab.getBoundingClientRect(), rail = tabs.getBoundingClientRect();
        if (item.top < rail.top) tabs.scrollTop += item.top - rail.top;
        else if (item.bottom > rail.bottom) tabs.scrollTop += item.bottom - rail.bottom;
    }
}

function addChildButton(owner, itemName, onAdd) {
    const append = button('添加' + itemName, () => add(itemName, onAdd), 'mini', '向' + owner + '添加' + itemName);
    append.setAttribute('aria-label', '添加' + itemName);
    return append;
}

function itemList(className, owner, itemName, rows) {
    const list = wrap(className, ...rows);
    list.setAttribute('role', 'group');
    list.setAttribute('aria-label', owner + '的' + itemName + '列表');
    if (!rows.length) {
        list.append(el('span', 'hint', '暂无' + itemName));
    }
    return list;
}

function singleTaskSettings(t) {
    const choices = [['all', '多工程 · 全部工程']];
    for (const s of t.servers) {
        const machine = s.name + '（' + address(s) + '）';
        for (const p of s.projects)
            choices.push([p.id, '单任务 · ' + machine + ' / ' + p.name + (p.path ? ' · ' + p.path : '')]);
        if (!s.projects.length) choices.push([s.id, '单任务 · ' + machine + ' / 新建工程']);
    }
    if (!t.servers.length) choices.push(['new', '单任务 · 新建物理机和工程']);
    dialog('单任务设置', [['执行目标', t.singleProjectId || 'all', false, choices]], id => {
        if (id === (t.singleProjectId || 'all')) return;
        if (id === 'all') delete t.singleProjectId;
        else {
            let machine = t.servers.find(s => s.id === id);
            if (id === 'new') {
                machine = newServer('物理机');
                t.servers.push(machine);
            }
            if (machine) {
                const project = newProject('工程');
                machine.projects.push(project);
                id = project.id;
            }
            if (!t.singleProjectId) parameterPanels.delete(t);
            t.singleProjectId = id;
        }
        changed();
        render();
    });
}

function projectPathPicker(input, machine, addressInput) {
    const manual = ':manual:';
    const picker = el('select');
    const selectedPath = el('span', 'selected-path');
    selectedPath.setAttribute('aria-hidden', 'true');
    const label = input.parentElement;
    input.replaceWith(wrap('project-path-select', picker, selectedPath));
    input.required = false;
    input.ariaLabel = '手动输入工程路径';
    input.placeholder = '构建机上的工程路径';
    const message = el('small', 'hint');
    message.setAttribute('role', 'status');
    const rescan = button('重新扫描', () => query(true), 'mini');
    label.after(input, wrap('discovery-status', message, rescan));
    let paths = [], endpoint, source, request;

    function showSelectedPath() {
        selectedPath.textContent = input.value;
        selectedPath.hidden = !input.hidden || !input.value;
        picker.title = selectedPath.hidden ? '' : input.value;
    }
    function choices() {
        const current = input.hidden && paths.find(p => p.configPath === input.value || p.fullPath === input.value);
        if (current) input.value = current.configPath;
        const value = input.hidden ? input.value : manual;
        const options = [['', '请选择 Unity 工程']];
        if (input.hidden && value && !current) options.push([value, '保留当前路径']);
        for (const path of paths) options.push([path.configPath, path.fullPath]);
        options.push([manual, '手动输入路径…']);
        setChoices(picker, options, value);
        showSelectedPath();
    }
    picker.onchange = () => {
        input.hidden = picker.value !== manual;
        if (input.hidden) input.value = picker.value;
        else input.focus();
        showSelectedPath();
    };
    async function query(refresh) {
        request?.abort();
        request = new AbortController();
        const {signal} = request;
        message.className = 'hint';
        if (!source) {
            rescan.disabled = true;
            message.textContent = '请先保存物理机地址，再选择磁盘上的工程。';
            return;
        }
        rescan.disabled = true;
        message.textContent = '正在从构建机获取工程，首次扫盘可能较慢…';
        try {
            const found = await api('servers/' + source.id + '/projects', 'POST', {revision, refresh, includeFullPaths: true}, signal);
            if (signal.aborted) return;
            paths = found;
            choices();
            message.textContent = paths.length ? '已发现 ' + paths.length + ' 个 Unity 工程' : '这台构建机未发现可访问的 Unity 工程。';
        } catch (err) {
            if (signal.aborted) return;
            message.className = 'error';
            message.textContent = err.message;
        } finally {
            if (!signal.aborted) rescan.disabled = false;
        }
    }
    function selectMachine() {
        let next = '';
        try { next = endpointOf(addressInput ? parseAddress(addressInput.value.trim()) : machine); } catch { }
        if (next === endpoint) return;
        if (endpoint !== undefined) input.value = '';
        endpoint = next;
        paths = [];
        input.hidden = true;
        choices();
        const known = savedGroups.flatMap(g => g.tasks.flatMap(t => t.servers)).filter(s => endpoint && endpointOf(s) === endpoint);
        source = known.find(s => s.id === machine.id) || known[0];
        query(false);
    }
    selectMachine();
    addressInput?.addEventListener('input', selectMachine);
    $('dialog').addEventListener('close', () => request?.abort(), {once: true});
    if (label === $('modalBody').firstElementChild) picker.focus();
}

function editSingleTarget(s, p) {
    const controls = dialog('修改执行目标', [['物理机名称', s.name], ['IP:端口', address(s)], ['工程名称', p.name], ['工程路径', p.path]],
        (machine, endpoint, project, path) => {
            if (!machine.trim() || !project.trim()) throw Error('请填写物理机和工程名称。');
            Object.assign(s, parseAddress(endpoint.trim()), {name: machine.trim()});
            Object.assign(p, {name: project.trim(), path: path.trim()});
            changed();
            render();
        });
    projectPathPicker(controls[3], s, controls[1]);
}

function taskView(g, t) {
    const card = el('article', 'task');
    const index = g.tasks.indexOf(t);
    const addMachine = addChildButton(t.name, '物理机', name => {
        const s = newServer(name);
        t.servers.push(s);
        open.add(s.id);
    });
    const targets = activeTargets(t);
    const single = t.singleProjectId ? targets[0] : null;
    const viewKey = single && currentUser.canRun && t.argumentType && single.project.path?.trim()
        ? JSON.stringify([t.id, single.project.id, endpointOf(single.server), single.project.path, t.argumentType]) : '';
    if (viewKey !== displayedSingleKey) {
        displayedSingleKey = viewKey;
        if (viewKey) pendingProjectQueries.set(single.project, {task: t, server: single.server, viewKey});
    }
    const settings = button('单任务设置', () => singleTaskSettings(t), 'mini');
    const controls = actions(t, g.tasks, '任务组', () => {
        const next = g.tasks[Math.min(index, g.tasks.length - 1)];
        if (next) sessionStorage.setItem('rpc-task-' + g.id, next.id);
    }, t.singleProjectId ? [settings] : [settings, addMachine]);
    card.append(wrap('row taskhead', el('h2', 'task-title', t.name), controls, status(t.id, 'task'),
        wrap('task-buttons', runButton(t.singleProjectId ? '刷新' : '刷新全部', t, single?.project, 'refresh', null, !targets.length),
            runButton(t.singleProjectId ? '执行' : '执行全部', t, single?.project, 'run', null, !targets.length))));
    const box = el('div', 'body');
    card.append(box);
    const layout = wrap('parameter-layout', wrap('pane-title', icon('settings'), '任务参数'), taskParameterBar(t));
    box.append(layout);
    if (parameterPanels.get(t) === 'task') {
        const params = el('div', 'params task-fields');
        params.id = 'taskFields';
        for (const field of editableTaskFields(t))
            params.append(parameterRow(field));
        layout.append(params);
    }
    const targetsPane = wrap('targets-pane', wrap('pane-title', icon('server'), '执行目标',
        el('small', '', targets.length + ' 个工程')));
    box.append(targetsPane);
    if (single) targetsPane.append(projectView(t, single.server, single.project));
    else if (t.singleProjectId) targetsPane.append(el('span', 'hint error', '选定的工程不存在，请重新设置执行目标。'));
    else targetsPane.append(itemList('machines', t.name, '物理机', t.servers.map(s => serverView(t, s))));
    return card;
}
function parameterRow(field) {
    const check = el('input');
    check.type = 'checkbox';
    check.checked = field.enabled;
    check.ariaLabel = '启用 ' + field.name;
    const isBool = ['True', 'False'].includes(field.kind);
    const value = el(field.enumValues ? 'select' : field.backendOnly && !isBool && !field.range ? 'textarea' : 'input');
    let editor = value;
    let output;
    if (field.enumValues) {
        for (const name of Object.keys(field.enumValues)) value.add(new Option(name, name));
        if (!Object.hasOwn(field.enumValues, field.text)) value.add(new Option(field.text + '（未选定）', field.text));
        value.value = field.text;
    } else if (isBool) {
        value.type = 'checkbox';
        value.setAttribute('role', 'switch');
        value.className = 'bool-switch';
        value.checked = field.text === 'true';
    } else if (field.range) {
        value.type = 'range';
        value.min = field.range.min;
        value.max = field.range.max;
        value.step = field.range.integer ? '1' : 'any';
        value.value = field.text;
        output = el('output', '', value.value);
        editor = wrap('range-control', value, output);
    } else {
        if (value.tagName === 'TEXTAREA') value.rows = 1;
        value.value = field.text;
        value.autocomplete = 'off';
        value.spellcheck = false;
    }
    value.ariaLabel = field.name;
    value.disabled = !field.enabled;
    check.onchange = () => {
        field.enabled = check.checked;
        value.disabled = !check.checked;
        explicitChanged();
    };
    value.oninput = event => {
        if (field.backendOnly && !event.isTrusted) return;
        field.text = isBool ? String(value.checked) : value.value;
        if (output) output.textContent = field.text;
        explicitChanged();
    };
    const label = el('span', '', field.name);
    if (field.backendOnly) label.append(el('small', 'field-source', '仅后台'));
    return wrap(field.backendOnly ? 'field backend-field' : 'field', check, label, editor);
}

function treeFold(id, name, addressText, onExpand) {
    const control = button(name, () => {
        const expanding = !open.has(id);
        if (expanding) open.add(id); else open.delete(id);
        render();
        if (expanding) onExpand?.();
    }, 'fold tree-fold');
    control.setAttribute('aria-expanded', String(open.has(id)));
    control.replaceChildren(el('span', 'node-name', name));
    if (addressText && addressText !== name) {
        control.append(' ', el('span', 'machine-address', addressText));
        control.title = name + ' · ' + addressText;
    }
    return control;
}

function itemHeader(kind, ...children) {
    const row = wrap('row item-head ' + kind, ...children);
    row.addEventListener('click', e => {
        if (!e.target.closest('button, .item-actions')) row.querySelector('.tree-fold').click();
    });
    return row;
}
function machineIndicator(server) {
    const dot = el('span', 'machine-indicator');
    dot.setAttribute('role', 'img');
    dot.dataset.endpoint = endpointOf(server);
    return dot;
}
function paintConnections(machines) {
    for (const dot of document.querySelectorAll('.machine-indicator')) {
        const online = machines?.[dot.dataset.endpoint];
        const state = online === true ? 'online' : online === false ? 'offline' : 'unknown';
        if (dot.dataset.state === state) continue;
        dot.dataset.state = state;
        dot.title = online === true ? '物理机在线' : online === false ? '物理机离线' : '物理机连接状态待确认';
        dot.setAttribute('aria-label', dot.title);
    }
}
function serverView(t, s) {
    const box = el('section', 'endpoint');
    const addr = address(s);
    const changeAddress = button('修改地址', () => dialog('修改物理机地址', [['IP:端口', addr]], text => {
        Object.assign(s, parseAddress(text.trim()));
        changed();
        render();
    }), 'mini');
    const machine = treeFold(s.id, s.name, addr);
    machine.prepend(machineIndicator(s));
    const addProject = button('添加工程实例', () => {
        const controls = dialog('添加工程实例', [['工程实例名称', ''], ['工程路径', '']], (name, path) => {
            if (!name.trim()) throw Error('请填写工程实例名称。');
            s.projects.push({...newProject(name.trim()), path: path.trim()});
            open.add(s.id);
            changed();
            render();
        }, '添加');
        projectPathPicker(controls[1], s);
    }, 'mini', '向' + s.name + '添加工程实例');
    box.append(itemHeader('machine-head', machine, status(s.id, 'connection'),
        actions(s, t.servers, '物理机', null, [changeAddress, addProject])));
    if (!open.has(s.id))
        return box;
    box.append(itemList('projects', s.name, '工程实例', s.projects.map(p => projectView(t, s, p))));
    return box;
}
function projectView(t, s, p) {
    const single = !!t.singleProjectId;
    const project = el('div', single ? 'project single-target' : 'project');
    const editPath = () => {
        const [input] = dialog('修改工程路径 · ' + p.name, [['工程路径', p.path]], value => {
            const next = value.trim();
            if (!next) throw Error('请选择或填写构建机上的工程路径。');
            if (p.path === next) return;
            p.path = next;
            changed();
            render();
        });
        projectPathPicker(input, s);
    };
    const pathClass = p.path ? 'project-path' : 'project-path missing';
    const path = el('span', pathClass, p.path || '未设置工程路径');
    path.title = p.path || '';
    if (single) {
        const machine = el('span', 'machine-address', address(s));
        machine.title = s.name;
        const edit = button('⚙', () => editSingleTarget(s, p), 'mini more', '修改目标 · ' + p.name);
        edit.setAttribute('aria-label', edit.title);
        edit.setAttribute('aria-haspopup', 'dialog');
        edit.setAttribute('aria-controls', 'dialog');
        project.append(wrap('row item-head single-project-head',
            el('span', 'node-name', p.name), wrap('project-identity', machineIndicator(s), machine, path), currentUser.canEdit && wrap('item-actions', edit)));
    } else {
        const fold = treeFold(p.id, p.name, null, () => {
            if (!currentUser.canRun) return;
            pendingProjectQueries.set(p, { task: t, server: s });
            flushProjectQueries();
        });
        project.append(itemHeader('projecthead', wrap('project-identity', fold, path), status(p.id, 'project'),
            actions(p, s.projects, '工程', null, [button('修改路径', editPath, 'mini')]),
            runButton('执行', t, p, 'run')));
    }
    if (single || open.has(p.id)) {
        for (const [operation, label] of [['describe', '远程函数'], ['query', '环境变量']]) {
            const content = el('div', operation === 'query' ? 'params environment' : '');
            content.setAttribute('role', 'group');
            content.setAttribute('aria-label', label);
            content.dataset.catalog = p.id;
            content.dataset.task = t.id;
            content.dataset.section = operation;
            project.append(content);
        }
    }
    return project;
}
const refreshing = new WeakSet();
function flushProjectQueries() {
    for (const [project, { task, server, viewKey }] of pendingProjectQueries) {
        const visible = viewKey ? viewKey === displayedSingleKey : open.has(project.id);
        if (!visible || (task.singleProjectId && task.singleProjectId !== project.id)) {
            pendingProjectQueries.delete(project);
            continue;
        }
        if (submittingProjectQueries.has(project) || refreshing.has(task) ||
            activity.jobs.some(j => !j.done && j.project === project.id)) continue;
        if (!task.argumentType || !project.path?.trim()) {
            pendingProjectQueries.delete(project);
            notice('请先选择任务参数类型并填写工程路径。');
            continue;
        }
        const saved = savedTask(task);
        const machine = saved?.servers.find(s => s.id === server.id);
        if (viewKey && saved?.singleProjectId !== project.id) continue;
        if (saved?.argumentType !== task.argumentType || (saved?.singleProjectId && saved.singleProjectId !== project.id) ||
            !machine || endpointOf(machine) !== endpointOf(server) ||
            machine.projects.find(p => p.id === project.id)?.path !== project.path) {
            if (viewKey) continue; // Wait for the selected target to be saved.
            pendingProjectQueries.delete(project);
            notice('请先保存工程配置，再展开刷新。');
            continue;
        }
        pendingProjectQueries.delete(project);
        const seq = generation;
        const fields = editableTaskFields(task).filter(f => !f.backendOnly && saved.fields.some(old =>
            sameField(old, f) && (old.enabled !== f.enabled || old.text !== f.text)));
        submittingProjectQueries.add(project);
        api('jobs', 'POST', { revision, task: task.id, project: project.id, operation: 'query', fields })
            .then(() => { if (seq === generation) return poll(); })
            .catch(e => { if (seq === generation) notice(e.message, true); })
            .finally(() => submittingProjectQueries.delete(project));
    }
}

function runButton(label, t, p, operation, method = null, disabled = false) {
    const n = button(label, async () => {
        const discover = operation === 'refresh' && currentUser.canEdit;
        if (discover && refreshing.has(t)) return;
        if (discover) refreshing.add(t);
        const seq = generation;
        try {
            if (discover) {
                paint();
                await save();
                if (seq !== generation || !await queryTypes(t) || !t.argumentType) return;
            }
            let fields;
            if (currentUser.canEdit) await save();
            else fields = runDrafts.get(t)?.filter((f, i) => f.enabled !== t.fields[i].enabled || f.text !== t.fields[i].text);
            if (seq !== generation) return;
            await api('jobs', 'POST', { revision, task: t.id, project: p?.id ?? null, operation, method, fields });
            if (p && pendingProjectQueries.get(p)?.viewKey) pendingProjectQueries.delete(p);
            await poll();
        } finally {
            if (discover) { refreshing.delete(t); if (seq === generation) paint(); }
        }
    }, operation === 'run' || operation === 'refresh' ? 'run mini' : 'mini');
    n.dataset.run = p?.id || t.id;
    if (!p) n.prepend(icon(operation === 'run' ? 'run' : 'refresh'));
    n.dataset.operation = operation;
    n.dataset.taskId = t.id;
    n.dataset.projectId = p?.id || '';
    n.dataset.invalid = String(disabled);
    if (method) n.setAttribute('aria-label', '执行 ' + method);
    return n;
}
function paintStatus(n, jobs) {
    const scope = n.dataset.scope;
    const rows = jobs.filter(j => j[scope] === n.dataset.status);
    n.replaceChildren();
    n.className = 'badge';
    n.title = '';
    if (!rows.length) return;
    const active = rows.filter(j => !j.done);
    const latest = active.findLast(j => j.total > 0) || active.at(-1) || rows.reduce((a, b) => (a.finishedAt || '') > (b.finishedAt || '') ? a : b);
    const batches = new Set(active.length ? active.map(j => j.batch) : [latest.batch]);
    const batch = rows.filter(j => batches.has(j.batch));
    const done = batch.filter(j => j.done).length, failed = batch.filter(j => j.failed).length;
    const operation = {run: '执行', describe: '获取函数', query: '查询', refresh: '刷新'}[latest.operation];
    const state = active.length ? operation + '中' : (latest.operation === 'refresh' ? '刷新' : '') + (failed ? '失败' : '完成');
    n.className = 'badge ' + (failed ? 'bad' : active.length ? 'running' : 'ok');
    n.textContent = scope === 'project' ? (active.length ? latest.state : state) : state + ' ' + done + '/' + batch.length;
    if (active.length && scope !== 'project') {
        if (scope === 'task' && latest.total > 0) n.append(' · 步骤 ' + Math.min(latest.index + 1, latest.total) + '/' + latest.total);
        n.append(' · ' + latest.state);
    }
    if (!active.length && latest.operation === 'refresh' && failed > 0 && failed < batch.length)
        n.textContent = '刷新完成 · ' + (done - failed) + ' 成功 / ' + failed + ' 失败';
    else if (failed && batch.length > 1) n.append(' · ' + failed + ' 失败');
    n.title = batch.map(j => j.label + ' · ' + j.state).join('\n');
    if (active.length) {
        const bar = el('progress');
        bar.setAttribute('aria-label', operation + '进度');
        bar.max = batch.length;
        if (done || batch.some(j => j.total)) bar.value = batch.reduce((sum, j) => sum + (j.done ? 1 : j.total ? j.index / j.total : 0), 0);
        n.append(' ', bar);
    }
}

function paintCatalog(n, jobs) {
    const task = group()?.tasks.find(t => t.id === n.dataset.task);
    const server = task?.servers.find(s => s.projects.some(p => p.id === n.dataset.catalog));
    if (!server) return;
    const project = server.projects.find(p => p.id === n.dataset.catalog);
    const url = endpointOf(server);
    const rows = jobs.filter(j => j.project === project.id && j.argumentType === task.argumentType && j.path === project.path &&
        (j.sourceUrl ? j.sourceUrl === url : url && j.endpoint === new URL(url).host));
    const functions = n.dataset.section === 'describe';
    const row = functions ? rows.findLast(j => j.methods != null) : rows.findLast(j => j.hasResult || j.result != null);
    const data = functions ? row?.methods : row?.result;
    const key = JSON.stringify([!!row, data]);
    if (n.dataset.rendered === key) return;
    n.dataset.rendered = key;
    n.replaceChildren();
    if (functions) {
        for (const name of data || [])
            n.append(wrap('row methodrow', el('span', 'method grow', name), runButton('执行', task, project, 'run', name)));
    } else if (data != null) {
        const result = JSON.parse(data);
        for (const [name, value] of Object.entries(result || {})) {
            const field = el('input');
            field.readOnly = true;
            field.ariaLabel = name;
            field.value = typeof value === 'string' ? value : JSON.stringify(value);
            if (/pass(word)?$/i.test(name)) field.type = 'password';
            n.append(wrap('field', el('span', '', name), field));
        }
    }
    n.hidden = !n.childElementCount;
}

function paint() {
    const jobs = activity.jobs;
    paintConnections(activity.machines);
    for (const row of document.querySelectorAll('[data-type-picker]')) row.updateOptions();
    for (const n of document.querySelectorAll('[data-status]')) paintStatus(n, jobs);
    for (const n of document.querySelectorAll('[data-catalog]')) paintCatalog(n, jobs);
    for (const n of document.querySelectorAll('[data-run]')) {
        const task = group()?.tasks.find(t => t.id === n.dataset.taskId);
        if (n.dataset.operation === 'refresh') {
            const available = task && configuredTargets(task).some(({project}) => !jobs.some(j => !j.done && j.project === project.id));
            n.disabled = !currentUser.canRun || refreshing.has(task) || (!currentUser.canEdit && !task?.argumentType) || !available;
            n.title = !available ? '当前没有已填写路径的空闲工程' : currentUser.canEdit ?
                '更新参数类型，并刷新已选类型的空闲工程' : '刷新已填写路径的空闲工程';
            continue;
        }
        const targets = task ? activeTargets(task).map(x => x.project).filter(p => !n.dataset.projectId || p.id === n.dataset.projectId) : [];
        const catalog = catalogFor(task);
        const missingPaths = targets.some(p => !p.path?.trim());
        n.disabled = !currentUser.canRun || n.dataset.invalid === 'true' || !task?.argumentType || !targets.length || missingPaths ||
            (catalog?.types && !selectedType(catalog.types, task.argumentType)) ||
            (catalog?.loading && targets.some(p => p.id === catalog.loading)) ||
            jobs.some(j => !j.done && (j.task === n.dataset.run || j.project === n.dataset.run));
    }
    const logs = activity.logs.filter(l => (!clearBefore || l.time > clearBefore) && (!$('groupFilter').value || l.group === $('groupFilter').value) && (!$('level').value || l.level === $('level').value));
    const logBox = $('logs'), key = JSON.stringify([logs.length, logs.at(0), logs.at(-1), $('level').value, $('groupFilter').value]);
    if (logBox.dataset.key !== key) {
        logBox.dataset.key = key;
        logBox.replaceChildren();
        for (const l of logs.slice().reverse()) {
            const line = el('div', 'log ' + l.level);
            line.append(el('small', '', new Date(l.time).toLocaleTimeString() + '   ' + l.label), document.createTextNode(l.text));
            logBox.append(line);
        }
        if (!logs.length)
            logBox.append(el('p', 'empty', '暂无执行日志'));
    }
}
async function poll() {
    if (polling || $('desk').hidden)
        return;
    polling = true;
    const seq = generation;
    try {
        const result = await api('activity');
        if (seq === generation) {
            activity = result;
            paint();
            flushProjectQueries();
        }
    }
    catch (err) {
        if (seq === generation && !$('desk').hidden) {
            activity.machines = {};
            paintConnections(activity.machines);
            notice(err.message, true);
        }
    }
    finally {
        polling = false;
    }
}
$('clear').onclick = () => { clearBefore = activity.logs.at(-1)?.time || ''; paint(); };
const logPanel = $('logPanel'), logDialog = $('logDialog'), logFullscreen = $('logFullscreen');
function syncLogFullscreen() {
    logFullscreen.title = logDialog.open ? '退出日志全屏' : '全屏显示执行日志';
    logFullscreen.setAttribute('aria-pressed', String(logDialog.open));
}
logDialog.addEventListener('close', () => {
    logDialog.before(logPanel);
    syncLogFullscreen();
    if (!$('desk').hidden) logFullscreen.focus({preventScroll:true});
});
logFullscreen.onclick = () => {
    if (logDialog.open) { logDialog.close(); return; }
    if ($('desk').hidden) return;
    logDialog.append(logPanel);
    logDialog.showModal();
    syncLogFullscreen();
    logFullscreen.focus();
};
$('groupFilter').onchange = $('level').onchange = paint;
setInterval(poll, 1100);
showLogin().catch(e => notice(e.message, true));
