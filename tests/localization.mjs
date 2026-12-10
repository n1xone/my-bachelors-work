// Kontrola textů, které bpmn-js a diagram-js předávají překladači.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { translations } from '../BpmnEditor/src/translate.js';
const root = path.resolve(import.meta.dirname, '..');
function* files(directory) {
  for (const file of fs.readdirSync(directory, { withFileTypes: true })) {
    const full = path.join(directory, file.name);
    if (file.isDirectory()) yield* files(full);
    else if (file.name.endsWith('.js')) yield full;
  }
}
const missing = new Set();
for (const packageName of ['bpmn-js', 'diagram-js']) {
  for (const file of files(path.join(root, 'BpmnEditor/node_modules', packageName, 'lib'))) {
    const text = fs.readFileSync(file, 'utf8');
    for (const match of text.matchAll(/(?:translate\(\s*|(?:label|description|title):\s*)'([^'\n]+)'/g)) {
      if (!(match[1] in translations)) missing.add(match[1]);
    }
  }
}
assert.deepEqual([...missing], [], 'Chybějící české překlady nástrojů BPMN');
assert.match(fs.readFileSync(path.join(root, 'BpmnEditor/index.html'), 'utf8'), /lang="cs"/);
console.log('ÚSPĚCH: Český jazyk stránky a překlady všech statických popisků nástrojů BPMN.');
