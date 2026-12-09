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
let currentUser = null, serviceFields = {};
let groups = [], revision = '', current = '', dirty = false, saving = null;
let savedGroups = [];
const newTypeDefaults = new WeakMap();
let activity = { jobs: [], logs: [] }, open = new Set(), clearBefore = '', timer = 0, polling = false, generation = 0;
const serviceEditors = new Map();
const parameterPanels = new WeakMap();
let copiedParameters = null;
const runDrafts = new WeakMap();
const visitedTasks = new Set();
const typeSources = new Map(), typeCatalogs = new Map();
function notice(message, error = false) {
    $('toast').textContent = message;
    $('toast').className = error ? 'error' : '';
    $('toast').hidden = false;
    clearTimeout(timer);
    timer = setTimeout(() => { $('toast').hidden = true; }, 5000);
}
function changed() { dirty = true; $('save').textContent = '保存配置 ·'; }
async function api(path, method = 'GET', data) {
    const r = await fetch('/api/' + path, { method, credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-RPC-Web': '1' },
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
    currentUser = null;
    serviceFields = {};
    $('viewTabs').hidden = true;
    $('accountsPage').hidden = true;
    $('accountList').replaceChildren();
    $('desk').hidden = true;
    $('dialog').close();
    serviceEditors.clear();
    $('auth').hidden = false;
    groups = [];
    savedGroups = [];
    typeSources.clear();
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
async function enter(user) {
    currentUser = user;
    const w = await api('workspace');
    groups = w.groups;
    savedGroups = structuredClone(groups);
    serviceFields = w.serviceFields;
    revision = w.revision;
    dirty = false;
    current = groups.find(g => g.id === sessionStorage.getItem('rpc-group'))?.id || groups[0]?.id || '';
    $('who').textContent = user.username;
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
        const previous = t.fields.find(old => sameField(old, f));
        return previous || { ...f, enabled: enableNew };
    });
    if (t.argumentType === type.id && JSON.stringify(fields) === JSON.stringify(t.fields)) return false;
    t.argumentType = type.id;
    t.fields = fields;
    changed();
    return true;
}

function sourcesFor(t) {
    return t.servers.flatMap(s => s.projects.filter(p => p.path?.trim()).map(p => ({
        project: p, label: s.name + ' / ' + p.name,
        key: JSON.stringify([p.id, endpointOf(s), p.path])
    })));
}
function endpointOf(s) {
    try {
        const target = address(s);
        return new URL(target.includes('://') ? target : 'http://' + target).href;
    } catch { return ''; }
}
function selectedSource(t, sources = sourcesFor(t)) {
    return sources.find(x => x.project.id === typeSources.get(t.id)) || sources[0];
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
    const source = selectedSource(t);
    if (!source) throw Error('请先添加物理机和工程实例，并设置工程路径。');
    const previous = typeCatalogs.get(source.key);
    if (previous?.loading) return;
    const state = { types: previous?.types, loading: true, error: '' };
    const seq = generation;
    typeCatalogs.set(source.key, state);
    paint();
    try {
        await save();
        if (seq !== generation || selectedSource(t)?.key !== source.key) return;
        const types = await api('projects/' + source.project.id + '/types', 'POST', { revision });
        if (seq !== generation) return;
        state.types = types;
        if (selectedSource(t)?.key === source.key) {
            const selected = selectedType(types, t.argumentType);
            if (selected && applyType(t, selected, false)) render();
        }
    } catch (e) {
        if (seq === generation) state.error = e.message;
    } finally {
        state.loading = false;
        if (seq === generation) paint();
    }
}

function typeControls(t) {
    const source = select('查询来源工程', [], '', value => {
        typeSources.set(t.id, value);
        const catalog = typeCatalogs.get(selectedSource(t)?.key);
        const match = selectedType(catalog?.types, t.argumentType);
        if (match && applyType(t, match, false)) render(); else paint();
    });
    const picker = select('参数类型', [], '', value => {
        if (value !== t.argumentType && serviceEditors.get(t.id)?.dataset.dirty &&
            !window.confirm('切换参数类型会放弃当前任务尚未保存的隐式参数，继续吗？')) {
            picker.value = t.argumentType;
            return;
        }
        if (!value) {
            t.argumentType = '';
            t.fields = [];
            changed();
            render();
            return;
        }
        const types = typeCatalogs.get(selectedSource(t)?.key)?.types || [];
        const type = types.find(x => x.id === value);
        if (type && applyType(t, type, true)) render();
    });
    picker.disabled = !currentUser.canEdit;
    picker.onfocus = () => {
        const source = selectedSource(t);
        if (source && !typeCatalogs.has(source.key)) queryTypes(t).catch(e => notice(e.message, true));
    };
    const refresh = button('查询类型', () => queryTypes(t), 'mini');
    const message = el('span', 'hint');
    source.className = 'type-source';
    const row = wrap('row type-row', el('span', 'cap', '参数类型'), picker, refresh, source, message);
    row.dataset.typePicker = t.id;
    row.updateOptions = () => {
        const sources = sourcesFor(t), selected = selectedSource(t, sources);
        const catalog = typeCatalogs.get(selected?.key);
        const types = catalog?.types;
        const options = (types || []).map(type => [type.id,
            types.some(other => other.id !== type.id && other.name === type.name) ? type.id : type.name]);
        const match = selectedType(types, t.argumentType);
        if (t.argumentType && !match)
            options.unshift([t.argumentType, t.argumentType.split(',')[0] + (types ? '（此工程未提供）' : '')]);
        setChoices(picker, [['', '选择具体类型'], ...options], match?.id || t.argumentType);
        setChoices(source, sources.map(x => [x.project.id, x.label]), selected?.project.id || '');
        source.hidden = !currentUser.canEdit || sources.length < 2;
        refresh.hidden = !currentUser.canEdit;
        refresh.disabled = !selected || !!catalog?.loading || activity.jobs.some(j => !j.done && j.project === selected.project.id);
        refresh.textContent = catalog?.loading ? '查询中…' : '查询类型';
        refresh.title = selected ? '从 ' + selected.label + ' 查询参数类型' : '请先设置工程实例的路径';
        message.textContent = catalog?.error || (types && !types.length ? '该工程没有具体的 RPC 参数类型。' : '');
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
        const source = copiedParameters.find(f => sameField(f, field));
        if (source) { apply(target, source); matched++; }
    }
    notice(matched ? '已粘贴 ' + matched + ' 个参数' : '当前列表没有名称和类型匹配的参数。', !matched);
    return matched > 0;
}

function taskParameterBar(t) {
    const expanded = parameterPanels.get(t) === 'task';
    const control = button((expanded ? '▾ ' : '▸ ') + '显式参数', () => toggleParameterPanel(t, 'task'), 'fold');
    control.id = 'taskParams';
    control.setAttribute('aria-expanded', String(expanded));
    control.setAttribute('aria-controls', 'taskFields');
    const bar = wrap('parameter-bar task-param-bar', control);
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
        throw Error('地址格式为 主机:端口，例如 127.0.0.1:8888。');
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
    return dirty || [...serviceEditors.values()].some(form => form.dataset.dirty === 'true');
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
}
$('dialog').addEventListener('close', () => {
    if (!$('dialog').open) { $('modalBody').replaceChildren(); $('modalForm').onsubmit = null; }
});
$('cancel').onclick = () => $('dialog').close();

// Accept manual edits and explicit backend-parameter pastes, not browser autofill.
function serviceFieldValue(control, initial) {
    let displayed, draft;
    function set(value) {
        draft = value;
        control.value = value;
        displayed = control.value;
    }
    set(initial);
    control.oninput = event => {
        if (!event.isTrusted || (CSS.supports('selector(:autofill)') && control.matches(':autofill'))) {
            control.value = displayed;
            return;
        }
        displayed = draft = control.value;
    };
    function read() {
        if (control.value !== displayed) throw Error('检测到自动填充，请手动输入或粘贴隐式参数后再保存。');
        return draft;
    }
    return {set, read};
}

function serviceRowEditor(field, entry) {
    const row = el('div', 'field service-row');
    row.field = field;
    const enable = el('input');
    enable.type = 'checkbox';
    enable.checked = !!entry;
    enable.ariaLabel = '启用隐式参数 ' + field.name;
    const value = el('textarea');
    value.rows = 1;
    value.autocomplete = 'off';
    value.placeholder = field.kind;
    value.ariaLabel = field.name + ' 隐式参数值';
    value.spellcheck = false;
    value.setAttribute('autocapitalize', 'none');
    value.disabled = !enable.checked;
    enable.onchange = () => { value.disabled = !enable.checked; };
    const content = serviceFieldValue(value, entry?.value ?? '');
    const initialText = value.value;
    row.isChanged = () => enable.checked !== !!entry || value.value !== initialText;
    const id = entry?.id ?? uid();
    row.read = () => {
        if (!enable.checked) return null;
        return {id, name: field.name, value: content.read()};
    };
    row.snapshot = () => ({name: field.name, kind: field.kind, enabled: enable.checked, text: content.read()});
    row.paste = source => {
        enable.checked = source.enabled;
        value.disabled = !enable.checked;
        content.set(source.text);
    };
    row.append(enable, el('span', '', field.name), value);
    return row;
}

function serviceEditor(t) {
    const form = $('serviceTemplate').content.firstElementChild.cloneNode(true);
    const toggle = form.querySelector('#serviceParams'), body = form.querySelector('#serviceBody');
    const tools = form.querySelector('.parameter-tools'), undo = form.querySelector('[type=reset]');
    const submit = form.querySelector('#saveService'), fields = body.querySelector('fieldset');
    const copy = tools.querySelector('#copyService'), paste = tools.querySelector('#pasteService');
    const entries = body.querySelector('#serviceEntries'), hint = body.querySelector('[role=status]'), error = body.querySelector('.error');
    const path = 'tasks/' + t.id + '/parameters', seq = generation;
    let saved = null, busy = false, activeType, version = 0;
    function update() {
        toggle.setAttribute('aria-expanded', String(!body.hidden));
        toggle.textContent = (body.hidden ? '▸ ' : '▾ ') + '隐式参数';
        tools.hidden = body.hidden || !t.argumentType;
        fields.disabled = copy.disabled = paste.disabled = submit.disabled = busy || !saved;
        undo.disabled = busy;
        undo.hidden = form.dataset.dirty !== 'true';
        hint.textContent = !t.argumentType ? '请先选择参数类型。' : busy ? (saved ? '正在保存…' : '正在读取…') :
            saved && !t.fields.length ? '当前类型没有字段。' : '';
    }
    function renderFields(keepDraft) {
        const old = keepDraft ? [...entries.children] : [];
        const rows = t.fields.map(f => old.find(row => sameField(row.field, f)) ||
            serviceRowEditor(f, saved.parameters.find(p => sameField(p, f))));
        entries.replaceChildren(...rows);
    }
    function restore(settings) {
        saved = settings;
        renderFields(false);
        delete form.dataset.dirty;
        error.textContent = '';
        serviceFields[t.id] = {argumentType: settings.argumentType, fields: settings.parameters.map(({name, kind}) => ({name, kind}))};
    }
    async function loadSettings() {
        const call = ++version;
        busy = true;
        saved = null;
        entries.replaceChildren();
        error.textContent = '';
        update();
        try {
            if (saving) await saving;
            if (!hasSavedFields(t, savedTask(t))) await save();
            if (generation !== seq || call !== version) return;
            const result = await api(path);
            if (generation !== seq || call !== version) return;
            if (result.argumentType !== activeType) throw Error('当前任务的参数类型已更改，请刷新工作台。');
            restore(result);
            if (form.isConnected) render();
        } catch (e) {
            if (call === version) error.textContent = e.message;
        } finally { if (call === version) { busy = false; update(); } }
    }
    form.syncType = () => {
        const expanded = parameterPanels.get(t) === 'backend';
        const opening = expanded && body.hidden;
        const typeChanged = activeType !== t.argumentType;
        body.hidden = !expanded;
        if (typeChanged) {
            activeType = t.argumentType;
            version++;
            saved = null;
            busy = false;
            delete form.dataset.dirty;
            entries.replaceChildren();
            error.textContent = '';
        } else if (saved && (entries.children.length !== t.fields.length ||
            t.fields.some((f, i) => !sameField(f, entries.children[i].field)))) renderFields(true);
        if (expanded && activeType && (opening || typeChanged) && !busy && !form.dataset.dirty) loadSettings();
        else update();
    };
    toggle.onclick = () => toggleParameterPanel(t, 'backend');
    function updateChanges() {
        if ([...entries.children].some(row => row.isChanged())) form.dataset.dirty = 'true';
        else delete form.dataset.dirty;
        update();
    }
    copy.onclick = () => {
        try {
            copyParameters([...entries.children].map(row => row.snapshot()));
        } catch (e) { error.textContent = e.message; }
    };
    paste.onclick = () => {
        if (!pasteParameters(entries.children, (row, source) => row.paste(source), row => row.field)) return;
        error.textContent = '';
        updateChanges();
    };
    form.oninput = e => { if (e.isTrusted) updateChanges(); };
    form.onreset = e => { e.preventDefault(); if (saved && !busy) { restore(saved); update(); } };
    form.onsubmit = async e => {
        e.preventDefault();
        if (!saved || busy) return;
        const call = ++version;
        busy = true;
        error.textContent = '';
        update();
        try {
            const parameters = [...entries.children].map(row => row.read()).filter(Boolean);
            const edit = {revision: saved.revision, argumentType: activeType, parameters};
            await save();
            if (seq !== generation || call !== version) return;
            const result = await api(path, 'PUT', edit);
            if (seq !== generation || call !== version) return;
            restore(result);
            render();
            notice('隐式参数已保存');
        } catch (e) {
            if (call === version) error.textContent = e.message;
        } finally { if (call === version) { busy = false; update(); } }
    };
    return form;
}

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
function actions(item, list, kind, onRemove, extra, addChild) {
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
    })), remove, ...(extra || []));
    const key = item.id + '-actions', label = kind + '操作 · ' + item.name;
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
    return wrap('item-actions', more, addChild, options);
}
const group = () => groups.find(g => g.id === current);
function setGroup(id) { current = id; sessionStorage.setItem('rpc-group', id); render(); }
function toggle(id) { if (open.has(id))
    open.delete(id);
else
    open.add(id); render(); }
function fold(id, label) { const n = button((open.has(id) ? '▾  ' : '▸  ') + label, () => toggle(id), 'fold'); n.setAttribute('aria-expanded', open.has(id)); return n; }
const newProject = name => ({ id: uid(), name, path: '', methods: '' });
const newServer = name => ({ id: uid(), name, scheme: 'http', host: '127.0.0.1', port: 8888, projects: [] });
function newTask(name) {
    return { id: uid(), name, argumentType: '', fields: [], methods: '', servers: [] };
}
function status(id, scope) { const n = el('span', 'badge'); n.dataset.status = id; n.dataset.scope = scope; return n; }
function render() {
    const g = group();
    $('addTask').hidden = !g || !currentUser.canEdit;
    const controls = g && actions(g, groups, '工程组', () => {
        for (const task of g.tasks) serviceEditors.delete(task.id);
        current = groups[0]?.id || '';
        sessionStorage.setItem('rpc-group', current);
    });
    $('groupTools').replaceChildren();
    $('groupTabs').replaceChildren();
    for (const item of groups) {
        const tab = button(item.name, () => setGroup(item.id), '', item.name);
        tab.setAttribute('aria-current', item.id === current);
        tab.append(status(item.id, 'group'));
        $('groupTabs').append(wrap('tab', tab));
    }
    if (currentUser.isAdmin) $('groupTools').append(button('＋', () => add('工程组', name => {
        const g = { id: uid(), name, tasks: [] };
        for (const label of ['Raw', 'Res']) {
            const t = newTask(label);
            const s = newServer('本机');
            s.projects.push(newProject(name));
            t.servers.push(s);
            g.tasks.push(t);
        }
        groups.push(g);
        current = g.id;
    }), 'mini', '添加工程组'));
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
        tab.append(el('span', 'task-label', task.name), status(task.id, 'task'));
        tab.onkeydown = e => {
            const last = g.tasks.length - 1;
            const next = {ArrowUp: index ? index - 1 : last, ArrowDown: index === last ? 0 : index + 1, Home: 0, End: last}[e.key];
            if (next !== undefined) { e.preventDefault(); activate(g.tasks[next]); }
        };
        tabs.append(tab);
    }
    if (!visitedTasks.has(active.id)) {
        visitedTasks.add(active.id);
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
    const append = button('＋', () => add(itemName, onAdd), 'mini add-child', '向' + owner + '添加' + itemName);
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

function taskView(g, t) {
    const card = el('article', 'task');
    const index = g.tasks.indexOf(t);
    const addMachine = addChildButton(t.name, '物理机', name => {
        const s = newServer(name);
        t.servers.push(s);
        open.add(s.id);
    });
    const controls = actions(t, g.tasks, '任务组', () => {
        serviceEditors.delete(t.id);
        const next = g.tasks[Math.min(index, g.tasks.length - 1)];
        if (next) sessionStorage.setItem('rpc-task-' + g.id, next.id);
    }, null, addMachine);
    const noProjects = !t.servers.some(s => s.projects.length);
    card.append(wrap('row taskhead', el('h2', 'task-title', t.name), controls, status(t.id, 'task'),
        wrap('task-buttons', runButton('刷新全部', t, null, 'refresh', null, noProjects), runButton('执行全部', t, null, 'run', null, noProjects))));
    const box = el('div', 'body');
    card.append(box);
    box.append(typeControls(t));
    const layout = wrap('parameter-layout', taskParameterBar(t));
    box.append(layout);
    if (currentUser.canEdit) {
        if (!serviceEditors.has(t.id)) serviceEditors.set(t.id, serviceEditor(t));
        const form = serviceEditors.get(t.id);
        form.syncType();
        layout.append(form);
    }
    if (parameterPanels.get(t) === 'task') {
        const params = el('div', 'params task-fields');
        params.id = 'taskFields';
        for (const field of editableTaskFields(t))
            params.append(parameterRow(field, fromService(t, field)));
        layout.append(params);
    }
    box.append(itemList('machines', t.name, '物理机', t.servers.map(s => serverView(t, s))));
    return card;
}
function fromService(t, field) {
    const settings = serviceFields[t.id];
    return settings?.argumentType === t.argumentType && settings.fields.some(f => sameField(f, field));
}
function parameterRow(field, usesImplicit) {
    const check = el('input'), value = el('input');
    check.type = 'checkbox';
    check.checked = field.enabled;
    check.ariaLabel = '启用 ' + field.name;
    value.type = /pass(word)?$/i.test(field.name) ? 'password' : 'text';
    value.ariaLabel = value.placeholder = field.name;
    value.value = field.text;
    value.disabled = !field.enabled;
    check.onchange = () => {
        field.enabled = check.checked;
        value.disabled = !check.checked;
        explicitChanged();
    };
    value.oninput = () => {
        field.text = value.value;
        explicitChanged();
    };
    const label = el('span', '', field.name);
    if (usesImplicit) label.append(el('small', 'field-source', '执行时用隐式值'));
    return wrap('field', check, label, value);
}

function treeFold(id, name, addressText) {
    const control = fold(id, name);
    control.classList.add('tree-fold');
    control.replaceChildren(el('span', 'node-name', name));
    if (addressText && addressText !== name) {
        control.append(' ', el('span', 'machine-address', addressText));
        control.title = name + ' · ' + addressText;
    }
    return control;
}

function itemHeader(kind, id, ...children) {
    const row = wrap('row item-head ' + kind, ...children);
    row.addEventListener('click', e => {
        if (!e.target.closest('button, .item-actions')) toggle(id);
    });
    return row;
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
    const addProject = addChildButton(s.name, '工程实例', name => {
        s.projects.push(newProject(name));
        open.add(s.id);
    });
    box.append(itemHeader('machine-head', s.id, machine, status(s.id, 'connection'),
        actions(s, t.servers, '物理机', null, [changeAddress], addProject)));
    if (!open.has(s.id))
        return box;
    const projects = s.projects.map(p => {
        const project = el('div', 'project');
        const editPath = () => dialog('修改工程路径 · ' + p.name, [['工程路径', p.path]], value => {
            const next = value.trim();
            if (!next) throw Error('请填写构建机上的工程路径。');
            if (p.path === next) return;
            p.path = next;
            changed();
            render();
        });
        const pathClass = p.path ? 'project-path' : 'project-path missing';
        const path = el('span', pathClass, p.path || '未设置工程路径');
        path.title = p.path || '';
        const identity = wrap('project-identity', treeFold(p.id, p.name), path);
        project.append(itemHeader('projecthead', p.id, identity, status(p.id, 'project'),
            actions(p, s.projects, '工程', null, [button('修改路径', editPath, 'mini')]),
            runButton('执行', t, p, 'run')));
        if (open.has(p.id)) {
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
    });
    box.append(itemList('projects', s.name, '工程实例', projects));
    return box;
}
function runButton(label, t, p, operation, method = null, disabled = false) {
    const n = button(label, async () => {
        let fields;
        if (currentUser.canEdit) await save();
        else fields = runDrafts.get(t)?.filter((f, i) => f.enabled !== t.fields[i].enabled || f.text !== t.fields[i].text);
        await api('jobs', 'POST', { revision, task: t.id, project: p?.id ?? null, operation, method, fields });
        await poll();
    }, operation === 'run' || operation === 'refresh' ? 'run mini' : 'mini');
    n.dataset.run = p?.id || t.id;
    n.dataset.operation = operation;
    n.dataset.taskId = t.id;
    n.dataset.projectId = p?.id || '';
    n.dataset.invalid = String(disabled);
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
            n.append(wrap('row methodrow', el('span', 'method grow', name), runButton('执行 ' + name, task, project, 'run', name)));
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
    for (const row of document.querySelectorAll('[data-type-picker]')) row.updateOptions();
    for (const n of document.querySelectorAll('[data-status]')) paintStatus(n, jobs);
    for (const n of document.querySelectorAll('[data-catalog]')) paintCatalog(n, jobs);
    for (const n of document.querySelectorAll('[data-run]')) {
        const task = group()?.tasks.find(t => t.id === n.dataset.taskId);
        if (n.dataset.operation === 'refresh') {
            const available = task && sourcesFor(task).some(s => !typeCatalogs.get(s.key)?.loading &&
                !jobs.some(j => !j.done && j.project === s.project.id));
            n.disabled = !currentUser.canRun || !task?.argumentType || !available;
            n.title = !task?.argumentType ? '请先选择参数类型' : available ? '刷新已填写路径的空闲工程' : '当前没有已填写路径的空闲工程';
            continue;
        }
        const targets = task?.servers.flatMap(s => s.projects).filter(p => !n.dataset.projectId || p.id === n.dataset.projectId) || [];
        const source = task && selectedSource(task), catalog = typeCatalogs.get(source?.key);
        const missingPaths = targets.some(p => !p.path?.trim());
        n.disabled = !currentUser.canRun || n.dataset.invalid === 'true' || !task?.argumentType || !targets.length || missingPaths ||
            (catalog?.types && !selectedType(catalog.types, task.argumentType)) ||
            (catalog?.loading && targets.some(p => p.id === source.project.id)) ||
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
        }
    }
    catch (err) {
        if (!$('desk').hidden)
            notice(err.message, true);
    }
    finally {
        polling = false;
    }
}
$('clear').onclick = () => { clearBefore = activity.logs.at(-1)?.time || ''; paint(); };
$('groupFilter').onchange = $('level').onchange = paint;
setInterval(poll, 1100);
showLogin().catch(e => notice(e.message, true));
