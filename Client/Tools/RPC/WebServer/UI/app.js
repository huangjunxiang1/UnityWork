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
    dots: 'M5 12h.1M12 12h.1M19 12h.1',
    rename: 'M4 20l4-1 12-12-4-4L4 15zM13 6l4 4',
    up: 'M12 20V4m-7 7 7-7 7 7',
    down: 'M12 4v16m-7-7 7 7 7-7',
    trash: 'M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7',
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
const foldedParameters = new WeakMap();
let copiedParameters = null;
const runDrafts = new WeakMap();
const visitedTasks = new Set();
const typeCatalogs = new Map();
function notice(message, error = false) {
    $('toast').textContent = message;
    $('toast').className = error ? 'error' : '';
    $('toast').hidden = false;
    clearTimeout(timer);
    timer = setTimeout(() => { $('toast').hidden = true; }, 5000);
}
function changed() { dirty = true; $('save').textContent = '保存配置 ·'; }
// A duplicated tab can inherit sessionStorage. Allocate a fresh slot on each sign-in.
function newLoginTab() {
    const id = Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2,'0')).join('');
    sessionStorage.setItem('rpc-login-tab', id);
    return id;
}
let loginTab = sessionStorage.getItem('rpc-login-tab') || newLoginTab();
$('authForm').addEventListener('submit', () => {
    $('loginTab').value = loginTab = newLoginTab();
});
async function api(path, method = 'GET', data, signal) {
    const r = await fetch('/api/' + path, { method, signal, credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-RPC-Web': '1', 'X-RPC-Tab':loginTab },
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
    devices = [];
    $('devicesPage').hidden = true;
    $('deviceList').replaceChildren();
    if ($('logDialog').open) $('logDialog').close();
    currentUser = null;
    $('viewTabs').hidden = true;
    $('accountsPage').hidden = true;
    $('accountList').replaceChildren();
    $('desk').hidden = true;
    $('dialog').close();
    $('auth').hidden = true;
    groups = [];
    savedGroups = [];
    typeCatalogs.clear();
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
    let state;
    try { state = await api('session'); }
    catch (error) { $('auth').hidden = false; throw error; }
    if (state.authenticated) {
        await enter(state.user);
        return;
    }
    $('auth').hidden = false;
    const failed = location.search === '?login=failed';
    $('authMessage').classList.toggle('error', failed);
    $('authMessage').textContent = failed ? '账号或密码错误，请重新输入。' : '';
    if (failed) history.replaceState(null, '', '/');
}
$('guestLogin').onclick = async () => {
    if ($('authButton').disabled) return;
    $('authButton').disabled = $('guestLogin').disabled = true;
    try {
        loginTab = newLoginTab();
        await api('guest', 'POST');
        await showLogin();
    }
    catch (err) {
        $('authMessage').classList.add('error');
        $('authMessage').textContent = err.message;
    }
    finally {
        $('authButton').disabled = $('guestLogin').disabled = false;
    }
};
let devices = [];
async function enter(user) {
    currentUser = user;
    const w = await api('workspace');
    devices = await api("devices");
    groups = w.groups;
    savedGroups = structuredClone(groups);
    revision = w.revision;
    dirty = false;
    current = groups.find(g => g.id === sessionStorage.getItem('rpc-group'))?.id || groups[0]?.id || '';
    $('who').replaceChildren(icon('user'), user.username);
    $('viewTabs').hidden = false;
    $('accountsTab').hidden = !user.isAdmin;
    $('devicesPage').classList.toggle('readonly', !user.isAdmin);
    $('deviceTitle').textContent = user.isAdmin ? '构建机授权' : '构建机列表';
    setPage('work');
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
        if (previous?.backendOnly && !f.backendOnly) return {...f, enabled:false};
        if (previous && sameField(previous, f)) {
            const field = {...f, enabled: previous.enabled, text: previous.text};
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
    updateSaveState();
    return true;
}

function activeTargets(t) {
    return t.instances.map(project => ({server:project, project}));
}
function configuredTargets(t) {
    return activeTargets(t).filter(({server, project}) => server.deviceId);
}
function endpointOf(s) { return s?.deviceId || ""; }
function typeCatalogKey(t) {
    return JSON.stringify(configuredTargets(t).map(({server, project}) => [project.id, endpointOf(server)]));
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
    const state = {key:typeCatalogKey(t), loading:true, error:''};
    typeCatalogs.set(t.id,state);
    const current = () => seq === generation && catalogFor(t) === state;
    paint();
    try {
        if (!t.instances.length) throw Error('请选择工程实例');
        if (t.instances.some(i => !devices.some(d => d.id === i.deviceId && d.online))) throw Error('工程实例离线或未授权');
        if (!savedTask(t) || typeCatalogKey(savedTask(t)) !== state.key) throw Error('请保存工程实例后刷新');
        const types = await api('tasks/' + t.id + '/types', 'POST', {revision});
        if (!current()) return false;
        state.types = types;
        const selected = selectedType(types,t.argumentType);
        if (!selected && t.argumentType) throw Error('所选工程未提供一致的参数定义');
        if (selected && currentUser.canEdit) applyType(t,selected,false);
        else if (selected) {
            t.fields = selected.fields;
            savedTask(t).fields = structuredClone(t.fields);
            runDrafts.delete(t);
        }
        return true;
    } catch (e) {
        if (current()) state.error = '未同步 · ' + e.message;
        return false;
    } finally {
        state.loading = false;
        if (current()) render();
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
        picker.title = t.instances.length === 1 ? '点击「刷新」更新可选类型' : '点击「刷新全部」更新可选类型';
        message.textContent = catalog?.loading ? '正在查询类型…' :
            catalog?.error || (!types ? (t.instances.length ? '未同步 · ' + picker.title : '请选择工程实例') : '');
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
        t.fields.every((f, i) => sameField(f, saved.fields[i]) && !!f.backendOnly === !!saved.fields[i].backendOnly);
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
    if (expanded && catalogFor(t)?.types && !catalogFor(t)?.error) {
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

function deviceLabel(d) {
    return d.name + ' / ' + (d.projectRoot || d.project) + ' · ' + d.platform + ' · ' + (d.online ? '在线' : '离线') + ' · ' + d.id.slice(0, 10);
}
function address(s) {
    const d = devices.find(d => d.id === s.deviceId && d.state === 'approved');
    return d ? deviceLabel(d) : s.deviceId ? '未授权 · ' + s.deviceId.slice(0, 10) : '请选择构建机';
}
const updatingDevices = new Set();
function drawDevices() {
    const list = $('deviceList');
    list.replaceChildren();
    if (!devices.length) list.append(el('p','hint','暂无工程实例。请先在构建机启动 Server。'));
    const sorted = [...devices].sort((a,b) => a.name.localeCompare(b.name) ||
        (a.project || '').localeCompare(b.project || '') || a.id.localeCompare(b.id));
    for (const d of sorted) {
        const allowed = d.state === 'approved';
        const state = allowed ? (d.online ? '在线' : '离线') : d.state === 'pending' ? '待授权' : '已禁用';
        const identity = wrap('device-machine',el('strong','',d.name),d.address && el('small','',d.address));
        const line = wrap('device-grid',identity,el('strong','device-path',d.projectRoot || d.project),el('span','',d.platform),
            el('span','device-state ' + (allowed && d.online ? 'online' : d.state),state));
        if (!currentUser.isAdmin) {
            list.append(wrap('device-row',line));
            continue;
        }
        const name = d.name + ' / ' + (d.projectRoot || d.project);
        const toggle = el('input','bool-switch');
        toggle.type = 'checkbox';
        toggle.setAttribute('role','switch');
        toggle.setAttribute('aria-label','允许 ' + name + ' ' + d.id.slice(0,8));
        toggle.checked = allowed;
        toggle.disabled = updatingDevices.has(d.id);
        const confirm = wrap('device-confirm');
        confirm.hidden = true;
        toggle.onchange = () => {
            toggle.checked = allowed;
            confirm.hidden = !confirm.hidden;
        };
        const apply = button(allowed ? '确认撤销' : '确认允许', async () => {
            if (updatingDevices.has(d.id)) return;
            const action = allowed ? 'revoke' : 'approve';
            updatingDevices.add(d.id);
            toggle.disabled = true;
            $('deviceError').textContent = '';
            try {
                await api('devices/' + d.id + '/' + action,'POST');
                devices = await api('devices');
                render();
            } catch (e) {
                $('deviceError').textContent = e.message;
            } finally {
                updatingDevices.delete(d.id);
                drawDevices();
            }
        },allowed ? 'mini' : 'primary');
        confirm.append(el('span','',allowed ? '撤销后会断开此工程的连接，停止接收新任务。' : '指纹与控制台一致，允许此工程接收任务？'),
            button('取消',()=>{confirm.hidden=true;toggle.focus();},'mini'),apply);
        const control = el('label','device-allow');
        control.append(toggle);
        line.append(control);
        const fingerprint = wrap('device-fingerprint',el('span','','设备指纹'),el('code','',d.id));
        list.append(wrap('device-row',line,fingerprint,confirm));
    }
    $('deviceCount').textContent = devices.length + ' 个工程实例 · ' + devices.filter(d=>d.online).length + ' 在线' +
        (currentUser.isAdmin ? ' · ' + devices.filter(d=>d.state === 'pending').length + ' 待授权' : '');
}
$('devicesTab').onclick = () => {
    if (!currentUser) return;
    $('deviceError').textContent = '';
    setPage('devices');
    drawDevices();
};
function storedConfig(value) {
    return JSON.stringify(value, (key, item) => key === 'enumValues' || key === 'range' ? undefined : item);
}
function updateSaveState() {
    dirty = storedConfig(groups) !== storedConfig(savedGroups);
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
    const submitted = JSON.parse(storedConfig(groups)), seq = generation;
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
function setPage(page) {
    const work = page === 'work';
    $('workspacePage').hidden = !work;
    $('groups').hidden = !work;
    $('save').hidden = !work || !currentUser?.canEdit;
    for (const key of ['accounts','devices']) $(key+'Page').hidden = page !== key;
    for (const key of ['work','accounts','devices']) $(key+'Tab').setAttribute('aria-pressed',String(page === key));
}
$('workTab').onclick = () => setPage('work');
$('accountsTab').onclick = () => {
    if (!currentUser?.isAdmin) return;
    setPage('accounts');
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
function actions(item, list, kind, onRemove) {
    if (!currentUser.canEdit) return null;
    const label = kind + '操作 · ' + item.name;
    const menu = el('div', 'operation-menu');
    menu.id = item.id + '-actions';
    menu.popover = 'auto';
    menu.setAttribute('role', 'group');
    menu.ariaLabel = label;
    const heading = el('strong', '', item.name);
    heading.title = item.name;
    menu.append(heading);
    const trigger = el('button', 'more');
    trigger.type = 'button';
    trigger.title = label;
    trigger.ariaLabel = label;
    trigger.popoverTargetElement = menu;
    trigger.append(icon('dots'));
    menu.addEventListener('beforetoggle', e => {
        if (e.newState !== 'open') return;
        const r = trigger.getBoundingClientRect();
        menu.style.left = Math.max(8, Math.min(r.left, innerWidth - 200)) + 'px';
        menu.style.top = Math.max(8, Math.min(r.bottom + 6, innerHeight - 222)) + 'px';
    });
    function command(text, glyph, fn, disabled = false) {
        const btn = button(text, () => {
            menu.hidePopover();
            trigger.focus({preventScroll:true});
            return fn();
        }, glyph);
        btn.prepend(icon(glyph));
        btn.disabled = disabled;
        menu.append(btn);
    }
    command('重命名', 'rename', () => dialog('重命名' + kind, [['名称', item.name]], value => {
        if (!value.trim()) throw Error('请填写名称。');
        item.name = value.trim();
        changed();
        render();
    }));
    function move(step) {
        const i = list.indexOf(item), j = i + step;
        if (i < 0 || j < 0 || j >= list.length) return;
        [list[i], list[j]] = [list[j], list[i]];
        changed();
        render();
        $(menu.id)?.previousElementSibling?.focus({preventScroll:true});
    }
    command('上移', 'up', () => move(-1), list[0] === item);
    command('下移', 'down', () => move(1), list.at(-1) === item);
    command('删除' + kind, 'trash', () => dialog('删除“' + item.name + '”？', [], () => {
        const index = list.indexOf(item);
        if (index < 0) return;
        list.splice(index, 1);
        onRemove?.();
        changed();
        render();
    }, '删除'));
    menu.onkeydown = e => {
        if (!['ArrowUp','ArrowDown'].includes(e.key)) return;
        e.preventDefault();
        const buttons = [...menu.querySelectorAll('button:enabled')];
        const i = buttons.indexOf(document.activeElement);
        buttons[(i + (e.key === 'ArrowUp' ? -1 : 1) + buttons.length) % buttons.length].focus();
    };
    return wrap('item-actions', trigger, menu);
}
function dismissActions(e) {
    const menu = document.querySelector('.operation-menu:popover-open');
    if (menu && e.target !== menu) menu.hidePopover();
}
window.addEventListener('resize', dismissActions);
document.addEventListener('scroll', dismissActions, true);
const group = () => groups.find(g => g.id === current);
function setGroup(id) { current = id; sessionStorage.setItem('rpc-group', id); render(); }
function newTask(name) {
    return { id: uid(), name, argumentType: '', fields: [], methods: '', instances: [] };
}
function status(id, scope) { const n = el('span', 'badge'); n.dataset.status = id; n.dataset.scope = scope; return n; }
function render() {
    const g = group();
    $('addTask').hidden = !g || !currentUser.canEdit;
    const addGroup = currentUser.isAdmin && button('＋', () => add('工程组', name => {
        const created = { id: uid(), name, tasks: [] };
        groups.push(created);
        current = created.id;
        sessionStorage.setItem('rpc-group', current);
    }), 'mini', '添加工程组');
    const controls = g ? actions(g, groups, '工程组', () => {
        current = groups[0]?.id || '';
        sessionStorage.setItem('rpc-group', current);
    }) : null;
    $('groupTools').replaceChildren();
    if (addGroup) {
        addGroup.ariaLabel = '添加工程组';
        $('groupTools').append(addGroup);
    }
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

function instanceCheck(t, d, selected) {
    if (!currentUser.canEdit) return null;
    const check = el('input', 'target-check');
    check.type = 'checkbox';
    check.checked = selected;
    check.ariaLabel = '执行目标 ' + (d.name || '') + ' / ' + (d.projectRoot || d.project || d.id);
    check.onchange = () => {
        t.instances = t.instances.filter(s => s.deviceId !== d.id);
        if (check.checked) t.instances.push({id:uid(), name:d.name + ' / ' + d.project, deviceId:d.id, methods:''});
        changed();
        render();
    };
    return check;
}

function instancePicker(t) {
    const box = el('div', 'instance-picker');
    const selected = new Map(t.instances.map(p => [p.deviceId, p]));
    for (const d of devices.filter(d => d.state === 'approved' && d.project)) {
        const p = selected.get(d.id);
        if (p) {
            box.append(projectView(t, p, instanceCheck(t, d, true)));
            selected.delete(d.id);
        } else if (currentUser.canEdit) {
            const label = el('label','instance-option');
            label.append(instanceCheck(t, d, false), el('span','',deviceLabel(d)));
            box.append(label);
        }
    }
    for (const p of selected.values())
        box.append(projectView(t, p, instanceCheck(t, {id:p.deviceId, name:p.name}, true)));
    if (!box.childElementCount)
        box.append(el('span','hint', currentUser.canEdit ? '暂无可选工程。请启动工程 Server，并由管理员在「构建机」中授权。' : '暂无执行目标'));
    return box;
}

function taskView(g, t) {
    const card = el('article', 'task');
    const index = g.tasks.indexOf(t);
    const targets = activeTargets(t);
    const single = t.instances.length === 1 ? targets[0] : null;
    const controls = actions(t, g.tasks, '任务', () => {
        const next = g.tasks[Math.min(index, g.tasks.length - 1)];
        if (next) sessionStorage.setItem('rpc-task-' + g.id, next.id);
    });
    card.append(wrap('row taskhead', el('h2', 'task-title', t.name), controls, status(t.id, 'task'),
        wrap('task-buttons', runButton(t.instances.length === 1 ? '刷新' : '刷新全部', t, single?.project, 'refresh', null, !targets.length),
            runButton(t.instances.length === 1 ? '执行' : '执行全部', t, single?.project, 'run', null, !targets.length))));
    const box = el('div', 'body');
    card.append(box);
    const layout = wrap('parameter-layout', wrap('pane-title', icon('settings'), '任务参数'), taskParameterBar(t));
    box.append(layout);
    if (parameterPanels.get(t) === 'task' && catalogFor(t)?.types && !catalogFor(t)?.error) {
        const params = el('div', 'task-fields');
        params.id = 'taskFields';
        const fields = editableTaskFields(t);
        const folded = foldedParameters.get(t) ?? new Set();
        foldedParameters.set(t, folded);
        for (const backend of [false, true]) {
            const rows = fields.filter(field => !!field.backendOnly === backend);
            if (!rows.length) continue;
            const group = el('details', backend ? 'param-group backend-group' : 'param-group');
            const header = el('summary');
            header.append(icon(backend ? 'server' : 'settings'), backend ? '仅后台参数' : '运行参数',
                el('small', '', String(rows.length)));
            group.open = !folded.has(backend);
            group.ontoggle = () => group.open ? folded.delete(backend) : folded.add(backend);
            group.append(header, ...rows.map(parameterRow));
            params.append(group);
        }
        if (params.childElementCount) layout.append(params);
    }
    const targetsPane = wrap('targets-pane', wrap('pane-title', icon('server'), '执行目标',
        el('small', '', targets.length + ' 个工程')));
    box.append(targetsPane);
    targetsPane.append(instancePicker(t));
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
    const label = el('label', '', field.name);
    label.prepend(check);
    return wrap('field', label, editor);
}

function treeFold(id, name) {
    const control = button(name, () => {
        const expanding = !open.has(id);
        if (expanding) open.add(id); else open.delete(id);
        render();
    }, 'fold tree-fold');
    control.setAttribute('aria-expanded', String(open.has(id)));
    control.replaceChildren(el('span', 'node-name', name));
    return control;
}

function itemHeader(kind, ...children) {
    const row = wrap('row item-head ' + kind, ...children);
    row.addEventListener('click', e => {
        if (!e.target.closest('button, input, .item-actions')) row.querySelector('.tree-fold').click();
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
        dot.title = online === true ? '构建机在线' : online === false ? '构建机离线' : '构建机连接状态待确认';
        dot.setAttribute('aria-label', dot.title);
    }
}
function projectView(t, p, check) {
    const single = t.instances.length === 1;
    const project = el('div', single ? 'project single-target' : 'project');
    const title = address(p);
    if (single) {
        project.append(wrap('row item-head single-project-head', check, machineIndicator(p), el('span','node-name',title)));
    } else {
        const fold = treeFold(p.id, title);
        project.append(itemHeader('projecthead',wrap('project-identity',check,machineIndicator(p),fold),status(p.id,'project'),runButton('执行',t,p,'run')));
    }
    const steps = el('div', 'step-progress');
    steps.dataset.steps = p.id;
    steps.hidden = true;
    project.append(steps);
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
function runButton(label, t, p, operation, method = null, disabled = false) {
    const n = button(label, async () => {
        const discover = operation === 'refresh';
        if (discover && refreshing.has(t)) return;
        if (discover) refreshing.add(t);
        const seq = generation;
        try {
            if (discover) {
                paint();
                if (currentUser.canEdit) await save();
                if (seq !== generation || !await queryTypes(t) || !t.argumentType) return;
            }
            let fields;
            if (currentUser.canEdit) await save();
            else fields = runDrafts.get(t)?.filter((f, i) => f.enabled !== t.fields[i].enabled || f.text !== t.fields[i].text);
            if (seq !== generation) return;
            await api('jobs', 'POST', { revision, task: t.id, project: p?.id ?? null, operation, method, fields });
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
        if (done || batch.some(j => j.total)) bar.value = batch.reduce((sum, j) => sum + (j.done ? 1 : j.total ? (j.index + (j.stepFinished ? 1 : 0)) / j.total : 0), 0);
        n.append(' ', bar);
    }
}

function paintSteps(n, jobs) {
    const job = jobs.find(j => j.project === n.dataset.steps && !j.done && j.operation === 'run' && j.total > 0);
    n.hidden = !job;
    if (!job) return;
    if (!n.childElementCount) {
        for (const label of ['整体进度', '当前阶段']) {
            const bar = el('progress');
            bar.max = 1;
            bar.setAttribute('aria-label', label);
            n.append(wrap('step-meter', el('span'), el('strong'), bar));
        }
    }
    const seconds = job.elapsedSeconds || 0;
    const elapsed = Math.floor(seconds / 60) + ':' + String(seconds % 60).padStart(2, '0');
    const [overall, stage] = n.children;
    const completed = job.index + (job.stepFinished ? 1 : 0);
    overall.children[0].textContent = job.state + ' · 步骤 ' + (job.index + 1) + '/' + job.total;
    overall.children[1].textContent = '已完成 ' + completed + '/' + job.total;
    overall.children[2].value = completed / job.total;
    stage.children[0].textContent = job.stepText || '执行中';
    stage.children[1].textContent = (job.fraction == null ? '' : Math.floor(job.fraction * 100) + '% · ') + elapsed;
    if (job.fraction == null) stage.children[2].removeAttribute('value');
    else stage.children[2].value = job.fraction;
}

function paintCatalog(n, jobs) {
    const task = group()?.tasks.find(t => t.id === n.dataset.task);
    const server = task?.instances.find(p => p.id === n.dataset.catalog);
    if (!server) return;
    const project = server;
    const url = endpointOf(server);
    const rows = jobs.filter(j => j.project === project.id && j.argumentType === task.argumentType &&
        j.endpoint === url);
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
        const entries = Object.entries(JSON.parse(data) || {});
        if (entries.length) n.append(el('div','environment-heading','环境变量'));
        for (const [name, value] of entries) {
            const field = el('input');
            field.readOnly = true;
            field.ariaLabel = name;
            field.value = value == null ? '' : typeof value === 'string' ? value : JSON.stringify(value);
            field.placeholder = '未返回值';
            if (/pass(word)?$/i.test(name)) field.type = 'password';
            n.append(wrap('field', el('span', '', name), field));
        }
    }
    n.hidden = !n.childElementCount;
}

function logMessage(text) {
    const message = el('div', 'log-message');
    let offset = 0;
    for (const match of text.matchAll(/https?:\/\/[^\s<>"'，。；！？]+/gi)) {
        const raw = match[0].replace(/[.,;!]+$/, '');
        let url;
        try { url = new URL(raw); } catch { continue; }
        if (url.username || url.password || raw.includes('••••')) continue;
        message.append(text.slice(offset, match.index));
        const link = el('a', '', raw);
        link.href = url.href;
        link.target = '_blank';
        link.rel = 'noopener noreferrer';
        const copy = button('复制', async () => {
            await navigator.clipboard.writeText(url.href);
            copy.textContent = '已复制';
            setTimeout(() => copy.textContent = '复制', 1600);
        }, 'copy-link', '复制链接');
        copy.ariaLabel = '复制链接';
        message.append(wrap('log-link', link, copy));
        offset = match.index + raw.length;
    }
    message.append(text.slice(offset));
    return message;
}

function paint() {
    const jobs = activity.jobs;
    paintConnections(activity.machines);
    for (const row of document.querySelectorAll('[data-type-picker]')) row.updateOptions();
    for (const n of document.querySelectorAll('[data-status]')) paintStatus(n, jobs);
    for (const n of document.querySelectorAll('[data-steps]')) paintSteps(n, jobs);
    for (const n of document.querySelectorAll('[data-catalog]')) paintCatalog(n, jobs);
    for (const n of document.querySelectorAll('[data-run]')) {
        const task = group()?.tasks.find(t => t.id === n.dataset.taskId);
        if (n.dataset.operation === 'refresh') {
            const available = task && configuredTargets(task).some(({project}) => !jobs.some(j => !j.done && j.project === project.id));
            n.disabled = !currentUser.canRun || !!catalogFor(task)?.loading || refreshing.has(task) || (!currentUser.canEdit && !task?.argumentType) || !available;
            n.title = !available ? '当前没有可用的空闲工程' : currentUser.canEdit ?
                '更新参数类型，并刷新已选类型的空闲工程' : '刷新可用的空闲工程';
            continue;
        }
        const targets = task ? activeTargets(task).map(x => x.project).filter(p => !n.dataset.projectId || p.id === n.dataset.projectId) : [];
        const catalog = catalogFor(task);
        n.disabled = !catalog?.types || !!catalog.error || !currentUser.canRun || n.dataset.invalid === 'true' || !task?.argumentType || !targets.length ||
            !selectedType(catalog.types, task.argumentType) ||
            jobs.some(j => !j.done && (j.task === n.dataset.run || j.project === n.dataset.run));
    }
    const logs = activity.logs.filter(l => (!clearBefore || l.time > clearBefore) && (!$('groupFilter').value || l.group === $('groupFilter').value) && (!$('level').value || l.level === $('level').value));
    const logBox = $('logs'), key = JSON.stringify([logs.length, logs.at(0), logs.at(-1), $('level').value, $('groupFilter').value]);
    if (logBox.dataset.key !== key) {
        logBox.dataset.key = key;
        logBox.replaceChildren();
        for (const l of logs.slice().reverse()) {
            const line = el('div', 'log ' + l.level);
            line.append(el('small', '', new Date(l.time).toLocaleTimeString() + '   ' + l.label), logMessage(l.text));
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
        const [result, next] = await Promise.all([api('activity'),api('devices')]);
        if (seq === generation) {
            activity = result;
            if (JSON.stringify(devices) !== JSON.stringify(next)) {
                devices = next;
                if (!$('devicesPage').hidden) drawDevices();
                if (!$('dialog').open && !$('tasks').contains(document.activeElement)) render();
            }
            paint();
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
