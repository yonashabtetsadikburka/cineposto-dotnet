import { test } from 'node:test';
import assert from 'node:assert/strict';
import { emulatePopovers, hasPopover, panelPlace } from '../js/panels.js';

const desktop = { width: 1440, height: 900 };

test('a panel opens under its button, from its left side', () => {
  assert.deepEqual(panelPlace({ left: 200, bottom: 100 }, 380, desktop), { left: 200, top: 108, maxHeight: 776 });
});

test('a panel stays inside the screen', () => {
  // Too far right: it moves left. Too far left: it keeps the margin.
  assert.equal(panelPlace({ left: 1300, bottom: 60 }, 380, desktop).left, 1440 - 380 - 16);
  assert.equal(panelPlace({ left: -40, bottom: 60 }, 380, desktop).left, 16);
  // A button near the bottom: the panel moves up, so there is room for something to read.
  const low = panelPlace({ left: 200, bottom: 880 }, 380, desktop);
  assert.equal(low.top, 900 - 240 - 16);
  assert.equal(low.maxHeight, 240);
});

test('a button scrolled out of the top leaves the panel on the screen', () => {
  assert.equal(panelPlace({ left: 200, bottom: -300 }, 380, desktop).top, 16);
});

// A small document for emulatePopovers: elements with attributes, classes, parents, listeners and focus.
class FakeElement {
  constructor(doc, attributes = {}) {
    this.doc = doc;
    this.attributes = { ...attributes };
    this.classes = new Set((attributes.class ?? '').split(' ').filter(Boolean));
    this.classList = {
      add: (name) => this.classes.add(name),
      remove: (name) => this.classes.delete(name),
      contains: (name) => this.classes.has(name),
    };
    this.parent = null;
    this.children = [];
    this.listeners = {};
    this.events = [];
  }

  append(...children) {
    for (const child of children) {
      child.parent = this;
      this.children.push(child);
    }
    return this;
  }

  getAttribute(name) { return this.attributes[name] ?? null; }

  hasAttribute(name) { return name in this.attributes; }

  contains(node) {
    for (let n = node; n; n = n.parent) if (n === this) return true;
    return false;
  }

  closest(selector) {
    assert.equal(selector, '[popovertarget]');
    for (let n = this; n; n = n.parent) if (n.hasAttribute?.('popovertarget')) return n;
    return null;
  }

  querySelector(selector) {
    assert.equal(selector, '[autofocus]');
    for (const child of this.children) {
      if (child.hasAttribute('autofocus')) return child;
      const found = child.querySelector(selector);
      if (found) return found;
    }
    return null;
  }

  addEventListener(type, listener) { (this.listeners[type] ??= []).push(listener); }

  dispatchEvent(event) {
    this.events.push(`${event.type}:${event.newState}`);
    for (const listener of this.listeners[event.type] ?? []) listener(event);
    return true;
  }

  focus() { this.doc.activeElement = this; }
}

class FakeDocument {
  constructor() {
    this.listeners = {};
    this.body = new FakeElement(this);
    this.activeElement = this.body;
  }

  element(attributes) { return new FakeElement(this, attributes); }

  all() {
    const found = [];
    const walk = (node) => { for (const child of node.children) { found.push(child); walk(child); } };
    walk(this.body);
    return found;
  }

  getElementById(id) { return this.all().find((e) => e.attributes.id === id) ?? null; }

  querySelectorAll(selector) {
    assert.equal(selector, '.panel.is-open');
    return this.all().filter((e) => e.classes.has('panel') && e.classes.has('is-open'));
  }

  addEventListener(type, listener) { (this.listeners[type] ??= []).push(listener); }

  fire(type, event) { for (const listener of this.listeners[type] ?? []) listener({ type, ...event }); }

  tap(target) {
    this.fire('pointerdown', { target });
    this.fire('click', { target });
  }
}

// Two panels, each with its button; the first has a close button and autofocus, as in the pages.
function page() {
  const doc = new FakeDocument();
  const area = doc.element({ id: 'areaPanel', class: 'panel', popover: '', autofocus: '' });
  const close = doc.element({ popovertarget: 'areaPanel', popovertargetaction: 'hide' });
  const closeIcon = doc.element();
  const field = doc.element();
  area.append(close.append(closeIcon), field);
  const prefs = doc.element({ id: 'prefsPanel', class: 'panel', popover: '' });
  const areaButton = doc.element({ popovertarget: 'areaPanel' });
  const areaButtonIcon = doc.element();
  const prefsButton = doc.element({ popovertarget: 'prefsPanel' });
  const outside = doc.element();
  doc.body.append(areaButton.append(areaButtonIcon), prefsButton, outside, area, prefs);
  emulatePopovers(doc);
  return { doc, area, close, closeIcon, field, prefs, areaButton, areaButtonIcon, prefsButton, outside };
}

test('without a DOM there is no popover to use', () => {
  assert.equal(hasPopover(), false);
});

test('without popover, a button opens its panel and closes it, with the events of the browser', () => {
  const { doc, area, areaButtonIcon } = page();

  doc.tap(areaButtonIcon);
  assert.equal(area.classList.contains('is-open'), true);
  assert.equal(doc.activeElement, area, 'the panel with autofocus takes the focus');

  doc.tap(areaButtonIcon);
  assert.equal(area.classList.contains('is-open'), false);
  assert.deepEqual(area.events, ['beforetoggle:open', 'toggle:open', 'beforetoggle:closed', 'toggle:closed']);
});

test('without popover, the close button, a touch outside and Esc close the panel', () => {
  const { doc, area, areaButton, closeIcon, outside, field } = page();

  doc.tap(areaButton);
  doc.tap(field);
  assert.equal(area.classList.contains('is-open'), true, 'a touch inside keeps it open');
  doc.tap(closeIcon);
  assert.equal(area.classList.contains('is-open'), false);

  doc.tap(areaButton);
  doc.tap(outside);
  assert.equal(area.classList.contains('is-open'), false);

  doc.tap(areaButton);
  doc.fire('keydown', { key: 'Enter' });
  assert.equal(area.classList.contains('is-open'), true);
  doc.fire('keydown', { key: 'Escape' });
  assert.equal(area.classList.contains('is-open'), false);
  assert.equal(doc.activeElement, areaButton, 'the focus goes back to the button');
});

test('without popover, one panel is open at a time', () => {
  const { doc, area, prefs, areaButton, prefsButton } = page();

  doc.tap(areaButton);
  doc.tap(prefsButton);

  assert.equal(area.classList.contains('is-open'), false);
  assert.equal(prefs.classList.contains('is-open'), true);
});
