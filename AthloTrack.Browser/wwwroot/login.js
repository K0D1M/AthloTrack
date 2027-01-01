// A real login form over the app's own login boxes. The app is drawn on a canvas, where browsers and
// password managers (Bitwarden…) see no fields, so the boxes the user types in are these.
// The app says where each goes (Services/LoginFormAutofill.cs). Values only ever go to the app.
let form, submitButton, onInput, onSubmit, quiet = false;
const fields = new Map();

const css = `
.athlo-login { position: fixed; inset: 0; margin: 0; pointer-events: none; z-index: 5; font-family: AthloManrope, 'Segoe UI', Roboto, sans-serif; }
.athlo-login .f { position: absolute; }
.athlo-login input { box-sizing: border-box; width: 100%; height: 100%; margin: 0; padding: 0 12px; pointer-events: auto;
  font: inherit; font-size: 16px; color: var(--fg); background: var(--bg); border: 1px solid var(--border); border-radius: var(--radius);
  outline: none; appearance: none; transition: border-color .15s, box-shadow .15s; }
.athlo-login input:focus { border-color: var(--accent); box-shadow: 0 0 0 1px var(--accent); }
.athlo-login input::placeholder { color: var(--muted); opacity: 1; }
.athlo-login input:-webkit-autofill { -webkit-text-fill-color: var(--fg); caret-color: var(--fg); box-shadow: 0 0 0 100px var(--bg) inset; }
.athlo-login .secret input { padding-right: 48px; }
.athlo-login .secret input::-ms-reveal { display: none; }
.athlo-login .eye { position: absolute; right: 2px; top: 0; width: 44px; height: 100%; padding: 0; border: 0; background: none;
  color: var(--muted); cursor: pointer; pointer-events: auto; display: grid; place-items: center; }
.athlo-login .eye[aria-pressed=true] { color: var(--accent); }
.athlo-login .text input { padding: 0; border: 0; background: var(--card); color: var(--muted); text-align: center; font-size: 14px; text-overflow: ellipsis; cursor: default; }
.athlo-login .text input:focus { box-shadow: none; }
.athlo-login .off, .athlo-login .go { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
`;
const eye = '<svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6m0-4.5C7 4.5 2.7 7.6 1 12c1.7 4.4 6 7.5 11 7.5s9.3-3.1 11-7.5c-1.7-4.4-6-7.5-11-7.5m0 12.5a5 5 0 1 1 0-10 5 5 0 0 1 0 10"/></svg>';

export function start(input, submit, font) {
  end(false);
  onInput = input;
  onSubmit = submit;
  if (!document.getElementById('athlo-login-css')) {
    const style = document.createElement('style');
    style.id = 'athlo-login-css';
    style.textContent = css;
    document.head.appendChild(style);
    if (font) new FontFace('AthloManrope', Uint8Array.from(atob(font), c => c.charCodeAt(0))).load().then(f => document.fonts.add(f), () => { });
  }
  form = document.createElement('form');
  form.className = 'athlo-login';
  form.method = 'post';
  form.noValidate = true; // the app checks the fields and shows the messages
  submitButton = document.createElement('button');
  submitButton.type = 'submit';
  submitButton.className = 'go';
  submitButton.tabIndex = -1;
  submitButton.textContent = 'Σύνδεση';
  form.appendChild(submitButton);
  form.addEventListener('submit', e => {
    e.preventDefault();
    if (!quiet) onSubmit();
  });
  document.body.appendChild(form);
}

export function colours(bg, fg, border, accent, muted, card, radius) {
  if (!form) return;
  for (const [k, v] of Object.entries({ bg, fg, border, accent, muted, card, radius: radius + 'px' })) form.style.setProperty('--' + k, v);
}

// mode: "box" (typed in), "text" (the remembered email), "off" (not on screen, still part of the form)
export function place(id, kind, label, placeholder, mode, x, y, w, h, opacity) {
  if (!form) return;
  let f = fields.get(id);
  if (!f) {
    const secret = kind !== 'username';
    const wrap = document.createElement('div');
    const input = document.createElement('input');
    input.id = input.name = 'athlo-' + id;
    input.type = secret ? 'password' : 'email';
    input.autocomplete = kind;
    input.setAttribute('aria-label', label);
    input.placeholder = placeholder;
    input.spellcheck = false;
    input.autocapitalize = 'none';
    input.addEventListener('input', () => onInput(id, input.value));
    input.addEventListener('change', () => onInput(id, input.value)); // some managers only send this
    input.addEventListener('mousedown', e => { if (f.mode === 'text') e.preventDefault(); });
    wrap.appendChild(input);
    if (secret) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'eye';
      b.tabIndex = -1;
      b.innerHTML = eye;
      b.setAttribute('aria-label', 'Εμφάνιση κωδικού');
      b.setAttribute('aria-pressed', 'false');
      b.addEventListener('mousedown', e => e.preventDefault()); // the cursor stays in the field
      b.addEventListener('click', () => {
        const show = input.type === 'password';
        input.type = show ? 'text' : 'password';
        b.setAttribute('aria-pressed', String(show));
      });
      wrap.appendChild(b);
    }
    form.insertBefore(wrap, submitButton);
    f = { wrap, input, secret };
    fields.set(id, f);
  }
  f.mode = mode;
  f.wrap.className = mode === 'off' ? 'off' : 'f' + (f.secret ? ' secret' : '') + (mode === 'text' ? ' text' : '');
  f.input.tabIndex = mode === 'box' ? 0 : -1;
  const s = f.wrap.style;
  s.left = x + 'px';
  s.top = y + 'px';
  s.width = mode === 'off' ? '' : w + 'px';
  s.height = mode === 'off' ? '' : h + 'px';
  s.opacity = opacity;
  s.visibility = opacity < 0.02 ? 'hidden' : '';
}

export function value(id, text) {
  const f = fields.get(id);
  if (f && f.input.value !== text) f.input.value = text;
}

export function remove(id) {
  fields.get(id)?.wrap.remove();
  fields.delete(id);
}

export function focus(id) {
  const f = fields.get(id);
  if (!f) return false;
  f.input.focus({ preventScroll: true });
  return document.activeElement === f.input;
}

// The app's own button was pressed: password managers listen for the form's submit.
export function submitted() {
  if (!form) return;
  quiet = true;
  try { form.requestSubmit(submitButton); } finally { quiet = false; }
}

// The browser or device asks for less motion (the app's «Λιγότερη κίνηση» follows it).
export const reducedMotion = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

export function end() {
  form?.remove();
  form = undefined;
  fields.clear();
}
