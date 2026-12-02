// Undo / redo. Every change is stored as a pair of "undo" and "redo" actions.
// Several changes can be grouped so one Ctrl+Z undoes them all (an AI request,
// for example).
import { emit } from './events.js';

// Undo keeps up to LIMIT steps, and drops the oldest ones when the pictures
// they remember would use more than MEMORY_BUDGET bytes, so big images
// can't eat all the computer's memory. Entries may say their size in `bytes`.
let LIMIT = 100;
let MEMORY_BUDGET = 1024 * 1024 * 1024; // 1 GB
let undoStack = [];
let redoStack = [];
let group = null;

const size = (e) => e.bytes || 0;
const total = (list) => list.reduce((n, e) => n + size(e), 0);

// Drops the oldest steps until the history fits its limits (always keeping
// the latest one).
function trim() {
  let used = total(undoStack) + total(redoStack);
  while (redoStack.length && used > MEMORY_BUDGET) used -= size(redoStack.shift());
  while (undoStack.length > 1 && (undoStack.length > LIMIT || used > MEMORY_BUDGET)) used -= size(undoStack.shift());
}

export function record(entry) {
  if (group) {
    group.entries.push(entry);
    return;
  }
  undoStack.push(entry);
  redoStack = [];
  trim();
  emit('history');
}

// Preferences: how many steps and how much memory Undo may keep.
export function configure({ limit, budget }) {
  if (limit > 0) LIMIT = limit;
  if (budget > 0) MEMORY_BUDGET = budget;
  trim();
  emit('history');
}

export function beginGroup(label) {
  if (group) return false;
  group = { label, entries: [] };
  return true;
}

export function endGroup() {
  if (!group) return;
  const { label, entries } = group;
  group = null;
  if (!entries.length) return;
  record({
    label,
    bytes: total(entries),
    undo: () => [...entries].reverse().forEach((e) => e.undo()),
    redo: () => entries.forEach((e) => e.redo()),
  });
}

// Runs fn so everything it records becomes one undo step (or joins the
// group already open, such as an AI request).
export function grouped(label, fn) {
  const mine = beginGroup(label);
  try {
    return fn();
  } finally {
    if (mine) endGroup();
  }
}

export function inGroup() {
  return Boolean(group);
}

export function undo() {
  if (group) return null;
  const entry = undoStack.pop();
  if (!entry) return null;
  entry.undo();
  redoStack.push(entry);
  emit('history');
  return entry.label;
}

export function redo() {
  if (group) return null;
  const entry = redoStack.pop();
  if (!entry) return null;
  entry.redo();
  undoStack.push(entry);
  emit('history');
  return entry.label;
}

export function clear() {
  undoStack = [];
  redoStack = [];
  group = null;
  emit('history');
}

// The steps for the History list: oldest first, then the ones that can be redone.
export function steps() {
  return { done: undoStack.map((e) => e.label), undone: [...redoStack].reverse().map((e) => e.label) };
}

// Undoes or redoes until exactly `count` steps are done.
export function goTo(count) {
  if (group) return;
  while (undoStack.length > count && undo());
  while (undoStack.length < count && redoStack.length && redo());
}

export function memoryUsed() {
  return total(undoStack) + total(redoStack);
}

export function labels() {
  return { undo: undoStack.at(-1)?.label || null, redo: redoStack.at(-1)?.label || null };
}
