// A reusable dialog for commands that need a few settings (Image Size,
// Brightness/Contrast...). Fields are described as a list; the dialog builds
// itself, shows live changes through onInput, and resolves with the values
// (or null if cancelled).
let dialog, form, body, title;

function ensure() {
  if (dialog) return;
  dialog = document.getElementById('form-dialog');
  form = document.getElementById('form-dialog-form');
  body = document.getElementById('form-dialog-body');
  title = document.getElementById('form-dialog-title');
}

export function showForm({ heading, fields, onInput, okLabel = 'OK' }) {
  ensure();
  title.textContent = heading;
  body.innerHTML = '';
  document.getElementById('form-dialog-ok').textContent = okLabel;
  const inputs = {};
  // Fields that draw themselves (type "custom"): f.build(box, changed) fills
  // the box and returns { get, update }. A field whose get() gives undefined
  // is only for show (a graph) and adds nothing to the values.
  const customs = {};

  const values = () => {
    const v = {};
    for (const f of fields) {
      if (f.type === 'custom') {
        const value = customs[f.id].get();
        if (value !== undefined) v[f.id] = value;
        continue;
      }
      const el = inputs[f.id];
      v[f.id] = f.type === 'checkbox' ? el.checked : f.type === 'select' || f.type === 'text' ? el.value : Number(el.value);
    }
    return v;
  };

  const refreshCustoms = () => {
    const v = values();
    for (const c of Object.values(customs)) c.update && c.update(v);
  };

  for (const f of fields) {
    if (f.type === 'custom') {
      const box = document.createElement('div');
      box.className = 'field custom-field';
      if (f.label) box.append(document.createTextNode(f.label));
      customs[f.id] = f.build(box, () => {
        if (onInput) onInput(values(), f.id);
      });
      body.appendChild(box);
      continue;
    }
    const row = document.createElement('label');
    row.className = f.type === 'checkbox' ? 'check' : 'field';
    if (f.type === 'checkbox') {
      const el = document.createElement('input');
      el.type = 'checkbox';
      el.checked = Boolean(f.value);
      inputs[f.id] = el;
      row.append(el, document.createTextNode(' ' + f.label));
    } else if (f.type === 'select') {
      row.append(document.createTextNode(f.label));
      const el = document.createElement('select');
      for (const [value, text] of f.options) {
        const o = document.createElement('option');
        o.value = value;
        o.textContent = text;
        el.appendChild(o);
      }
      el.value = f.value;
      inputs[f.id] = el;
      row.appendChild(el);
    } else if (f.type === 'range') {
      const head = document.createElement('span');
      head.className = 'range-head';
      const num = document.createElement('input');
      num.type = 'number';
      num.min = f.min;
      num.max = f.max;
      num.step = f.step || 1;
      num.value = f.value;
      head.append(document.createTextNode(f.label), num);
      const el = document.createElement('input');
      el.type = 'range';
      el.min = f.min;
      el.max = f.max;
      el.step = f.step || 1;
      el.value = f.value;
      el.addEventListener('input', () => (num.value = el.value));
      num.addEventListener('input', () => {
        el.value = num.value;
        el.dispatchEvent(new Event('input', { bubbles: true }));
      });
      inputs[f.id] = el;
      row.append(head, el);
    } else if (f.type === 'text') {
      row.append(document.createTextNode(f.label));
      const el = document.createElement('input');
      el.type = 'text';
      el.value = f.value || '';
      el.spellcheck = false;
      inputs[f.id] = el;
      row.appendChild(el);
    } else {
      row.append(document.createTextNode(f.label));
      const el = document.createElement('input');
      el.type = 'number';
      if (f.min !== undefined) el.min = f.min;
      if (f.max !== undefined) el.max = f.max;
      el.step = f.step || 1;
      el.value = f.value;
      el.required = true;
      inputs[f.id] = el;
      row.appendChild(el);
    }
    body.appendChild(row);
  }

  // onInput may return changes to other fields (used to keep proportions).
  let frame = 0;
  const handler = (e) => {
    if (!onInput) return refreshCustoms();
    const changedId = Object.keys(inputs).find((k) => inputs[k] === e.target || inputs[k].parentElement.contains(e.target));
    cancelAnimationFrame(frame);
    const update = onInput(values(), changedId);
    if (update) for (const [k, v] of Object.entries(update)) inputs[k].value = v;
    refreshCustoms();
  };
  body.oninput = handler;
  body.onchange = handler;

  return new Promise((resolve) => {
    dialog.onclose = () => {
      body.oninput = body.onchange = null;
      resolve(dialog.returnValue === 'ok' ? values() : null);
    };
    dialog.returnValue = '';
    refreshCustoms();
    dialog.showModal();
    const first = body.querySelector('input,select');
    if (first) first.focus();
  });
}
