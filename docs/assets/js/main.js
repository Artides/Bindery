'use strict';

const clipboardStatus = document.querySelector('#clipboard-status');
const snippets = document.querySelectorAll('.codebox code');
const tokens = /\/\/[^\n]*|<!--[\s\S]*?-->|#[^\n]*|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\b(?:using|namespace|public|private|internal|sealed|record|interface|enum|class|static|void|var|new|return|await|async|foreach|in|default|if|else|throw|throws|try|catch|finally|import|package|final|func|let|guard|case|switch|init|override|suspend|fun|val|while|true|false|null|do|break|then|cd)\b|\b[A-Z][A-Za-z0-9_]*\b|\b\d+(?:\.\d+)*\b/g;

for (const snippet of snippets) {
  const value = snippet.textContent;
  const bar = snippet.closest('.codebox').querySelector('.codebar');
  const copy = document.createElement('button');
  copy.type = 'button';
  copy.className = 'copy';
  copy.textContent = 'Copy';
  copy.setAttribute('aria-label', 'Copy ' + bar.textContent.trim());
  let reset;
  copy.addEventListener('click', async () => {
    clearTimeout(reset);
    try {
      await navigator.clipboard.writeText(value);
      copy.textContent = 'Copied';
      clipboardStatus.textContent = 'Copied to clipboard.';
    } catch {
      const selection = window.getSelection();
      const range = document.createRange();
      range.selectNodeContents(snippet);
      selection.removeAllRanges();
      selection.addRange(range);
      copy.textContent = 'Selected';
      clipboardStatus.textContent = 'Text selected. Use your device’s copy command.';
    }
    reset = setTimeout(() => {
      copy.textContent = 'Copy';
      clipboardStatus.textContent = '';
    }, 2200);
  });
  bar.append(copy);

  if (!snippet.dataset.language) continue;
  const fragment = document.createDocumentFragment();
  let end = 0;
  for (const match of value.matchAll(tokens)) {
    const [token] = match;
    // A literal # is common in prose embedded in code and in shell prompt labels.
    if (token.startsWith('#') && snippet.dataset.language !== 'sh') continue;
    fragment.append(value.slice(end, match.index));
    const span = document.createElement('span');
    span.className = /^\/\/|^<!--|^#/.test(token) ? 'tok-comment'
      : /^["']/.test(token) ? 'tok-string'
      : /^\d/.test(token) ? 'tok-number'
      : /^[A-Z]/.test(token) ? 'tok-type' : 'tok-keyword';
    span.textContent = token;
    fragment.append(span);
    end = match.index + token.length;
  }
  fragment.append(value.slice(end));
  snippet.replaceChildren(fragment);
}

const tabGroups = [];

for (const group of document.querySelectorAll('[data-tabs]')) {
  const panels = Array.from(group.querySelectorAll(':scope > [data-tab]'));
  const buttons = [];
  const strip = document.createElement('div');
  strip.className = 'tabstrip';
  strip.setAttribute('role', 'tablist');
  strip.setAttribute('aria-label', group.getAttribute('aria-label'));

  function activate(selected, focus = false) {
    for (const [index, panel] of panels.entries()) {
      const active = index === selected;
      panel.hidden = !active;
      buttons[index].tabIndex = active ? 0 : -1;
      buttons[index].setAttribute('aria-selected', String(active));
    }
    if (focus) buttons[selected].focus();
  }

  for (const [index, panel] of panels.entries()) {
    const button = document.createElement('button');
    button.type = 'button';
    button.id = panel.id + '-tab';
    button.textContent = panel.dataset.tab;
    button.setAttribute('role', 'tab');
    button.setAttribute('aria-controls', panel.id);
    panel.setAttribute('role', 'tabpanel');
    panel.setAttribute('aria-labelledby', button.id);
    button.addEventListener('click', () => activate(index));
    buttons.push(button);
    strip.append(button);
  }

  strip.addEventListener('keydown', event => {
    const current = buttons.indexOf(event.target);
    if (current < 0) return;
    const offsets = { ArrowRight: 1, ArrowLeft: -1 };
    let next;
    if (event.key in offsets) next = (current + offsets[event.key] + buttons.length) % buttons.length;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = buttons.length - 1;
    else return;
    event.preventDefault();
    activate(next, true);
  });
  group.prepend(strip);
  group.classList.add('ready');
  activate(Math.max(0, panels.findIndex(panel => '#' + panel.id === location.hash)));
  tabGroups.push({ panels, activate });
}

function showLinkedPanel(scroll = false) {
  for (const { panels, activate } of tabGroups) {
    const index = panels.findIndex(panel => '#' + panel.id === location.hash);
    if (index >= 0) {
      activate(index);
      if (scroll) panels[index].scrollIntoView();
    }
  }
}

window.addEventListener('hashchange', () => showLinkedPanel(true));
if (location.hash) showLinkedPanel();
for (const route of document.querySelectorAll('[data-route]')) {
  route.addEventListener('click', () => {
    const { panels, activate } = tabGroups[0];
    const index = panels.findIndex(panel => '#' + panel.id === route.hash);
    if (index >= 0) activate(index);
  });
}

const search = document.querySelector('#section-search');
if (search) {
  const menu = document.querySelector('.docs-menu');
  const compact = matchMedia('(max-width: 680px)');
  const sections = Array.from(document.querySelectorAll('.doc-section'));
  const sidebar = Array.from(document.querySelectorAll('#doc-links a'));
  const toc = document.querySelector('.page-toc');
  const tocList = toc.querySelector('ul');
  const filterStatus = document.querySelector('#filter-status');
  const searchText = sections.map(section => section.textContent.toLowerCase());
  let currentSection;
  let frame;

  function setMenu() {
    menu.open = !compact.matches;
  }
  setMenu();
  compact.addEventListener('change', setMenu);
  search.closest('.section-filter').hidden = false;

  search.addEventListener('input', () => {
    const terms = search.value.toLowerCase().trim().split(/\s+/).filter(Boolean);
    let count = 0;
    for (const [index, anchor] of sidebar.entries()) {
      const matches = terms.every(term => searchText[index].includes(term));
      anchor.parentElement.hidden = !matches;
      if (matches) count++;
    }
    filterStatus.textContent = terms.length ? (count ? count + (count === 1 ? ' section found' : ' sections found') : 'No sections found') : '';
  });

  for (const anchor of sidebar) {
    anchor.addEventListener('click', () => {
      if (compact.matches) menu.open = false;
    });
  }

  function updateNavigation() {
    frame = undefined;
    const threshold = document.querySelector('.site-header').getBoundingClientRect().height + 85;
    let active = sections[0];
    for (const section of sections) {
      if (section.getBoundingClientRect().top > threshold) break;
      active = section;
    }
    if (currentSection !== active) {
      currentSection = active;
      for (const anchor of sidebar) {
        if (anchor.hash === '#' + active.id) anchor.setAttribute('aria-current', 'location');
        else anchor.removeAttribute('aria-current');
      }
      tocList.replaceChildren();
      for (const heading of active.querySelectorAll('h3[id]')) {
        const item = document.createElement('li');
        const anchor = document.createElement('a');
        anchor.href = '#' + heading.id;
        anchor.textContent = heading.firstChild.textContent.trim();
        item.append(anchor);
        tocList.append(item);
      }
      toc.hidden = !tocList.children.length;
    }
    let sectionAnchor;
    for (const anchor of tocList.querySelectorAll('a')) {
      anchor.removeAttribute('aria-current');
      if (document.getElementById(anchor.hash.slice(1)).getBoundingClientRect().top <= threshold) sectionAnchor = anchor;
    }
    sectionAnchor?.setAttribute('aria-current', 'location');
  }
  function scheduleNavigation() {
    if (frame === undefined) frame = requestAnimationFrame(updateNavigation);
  }
  window.addEventListener('scroll', scheduleNavigation, { passive: true });
  window.addEventListener('resize', scheduleNavigation);
  menu.addEventListener('toggle', scheduleNavigation);
  updateNavigation();
}
