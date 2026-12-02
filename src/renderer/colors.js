// Foreground and background colors (the two swatches in the Color panel).
import { emit } from './events.js';

export const colors = { fg: '#000000', bg: '#ffffff' };

export function setColor(which, value) {
  colors[which] = value;
  emit('colors', colors);
}

export function swapColors() {
  [colors.fg, colors.bg] = [colors.bg, colors.fg];
  emit('colors', colors);
}

export function resetColors() {
  colors.fg = '#000000';
  colors.bg = '#ffffff';
  emit('colors', colors);
}

export function toHex(r, g, b) {
  return '#' + [r, g, b].map((v) => v.toString(16).padStart(2, '0')).join('');
}
