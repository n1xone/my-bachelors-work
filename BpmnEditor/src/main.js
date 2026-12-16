import Modeler from 'bpmn-js/lib/Modeler';
import { layoutProcess } from 'bpmn-auto-layout';
import 'bpmn-js/dist/assets/diagram-js.css';
import 'bpmn-js/dist/assets/bpmn-font/css/bpmn.css';
import 'bpmn-js/dist/assets/bpmn-font/css/bpmn-codes.css';
import './style.css';
import translate from './translate.js';

const modeler = new Modeler({ container: '#canvas', additionalModules: [{ translate: ['value', translate] }] });
const saveButton = document.querySelector('#save');
const saveState = document.querySelector('#save-state');
const fileName = document.querySelector('#file-name');
const modelPicker = document.querySelector('#model-picker');
const errorPanel = document.querySelector('#error-panel');
const selectionState = document.querySelector('#selection-state');
let dirty = false;
let saving = false;
let desktopMode = false;
const returnButton = document.querySelector("#return-app");
let loading = true;
let currentModelPath = null;

function setDirty(value) {
  dirty = value;
  saveButton.disabled = !dirty || saving;
  saveState.textContent = dirty ? 'Neuložené změny' : 'Všechny změny uloženy';
  saveState.classList.toggle('is-dirty', dirty);
}

async function populateModelPicker() {
  const response = await fetch('/api/models');
  if (!response.ok) throw new Error(await response.text());

  const models = await response.json();
  modelPicker.replaceChildren(...models.map((model) => new Option(model.label, model.value)));
  if (currentModelPath) modelPicker.value = currentModelPath;
}

async function loadModel(relativePath = currentModelPath) {
  const query = relativePath ? `?path=${encodeURIComponent(relativePath)}` : '';
  const response = await fetch(`/api/model${query}`);
  if (!response.ok) throw new Error(await response.text());
  const model = await response.json();
  currentModelPath = model.relativePath;
  desktopMode = model.desktopMode;
  fileName.textContent = model.engineAddress ? `${model.fileName} → ${model.engineAddress}` : model.fileName;
  document.title = `${model.fileName} | Editor BPMN`;
  document.querySelector('.local-badge').textContent = model.engineAddress
    ? `CÍL · ${new URL(model.engineAddress).host}`
    : 'MÍSTNÍ KONCEPT';
  modelPicker.value = model.relativePath;
  const modelDocument = new DOMParser().parseFromString(model.xml, 'application/xml');
  const hasDiagram = modelDocument.getElementsByTagNameNS('http://www.omg.org/spec/BPMN/20100524/DI', 'BPMNDiagram').length > 0;
  const xml = hasDiagram ? model.xml : await layoutProcess(model.xml);
  await modeler.importXML(xml);
  modeler.get('canvas').zoom('fit-viewport');
  errorPanel.hidden = true;
  loading = false;
  setDirty(false);
}

void (async function initialize() {
  try {
    await populateModelPicker();
    await loadModel();
  } catch (error) {
    errorPanel.hidden = false;
    errorPanel.textContent = `Model BPMN nelze otevřít: ${translate(error.message)}`;
    saveState.textContent = 'Načtení selhalo';
  }
})();

modelPicker.addEventListener('change', async () => {
  if (!modelPicker.value) return;
  if (dirty && !window.confirm('Zahodit neuložené změny a otevřít jiný model?')) {
    modelPicker.value = currentModelPath;
    return;
  }
  loading = true;
  try {
    await loadModel(modelPicker.value);
  } catch (error) {
    loading = false;
    modelPicker.value = currentModelPath;
    errorPanel.hidden = false;
    errorPanel.textContent = `Model BPMN nelze otevřít: ${translate(error.message)}`;
    saveState.textContent = 'Načtení selhalo';
  }
});

modeler.on('commandStack.changed', () => {
  if (!loading) setDirty(true);
});

modeler.on('selection.changed', ({ newSelection }) => {
  selectionState.textContent = newSelection.length
    ? `Počet vybraných prvků: ${newSelection.length}`
    : 'Vyberte prvek pro úpravu diagramu';
});

saveButton.addEventListener('click', async () => {
  saving = true;
  saveButton.disabled = true;
  returnButton.disabled = true;
  modelPicker.disabled = true;
  document.querySelector('.workspace').inert = true;
  saveState.textContent = desktopMode ? 'Aktualizuji Camundu… případné hodnoty vyplňte v aplikaci' : 'Aktualizuji Camundu… případné hodnoty vyplňte v terminálu';
  saveState.title = saveState.textContent;
  try {
    const { xml } = await modeler.saveXML({ format: true });
    const url = currentModelPath ? `/api/model?path=${encodeURIComponent(currentModelPath)}` : '/api/model';
    const response = await fetch(url, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/xml; charset=utf-8' },
      body: xml
    });
    if (!response.ok) throw new Error(await response.text());
    const result = await response.text();
    setDirty(false);
    saveState.textContent = result;
    saveState.title = result;
  } catch (error) {
    saveState.textContent = `Uložení selhalo: ${translate(error.message)}`;
    saveState.title = saveState.textContent;
    window.alert(`Camundu se nepodařilo aktualizovat.\n${translate(error.message)}`);
  } finally {
    saving = false;
    saveButton.disabled = !dirty;
    returnButton.disabled = false;
    modelPicker.disabled = false;
    document.querySelector('.workspace').inert = false;
  }
});

returnButton.addEventListener('click', async () => {
  if (saving) return;
  if (dirty && !window.confirm('Zahodit neuložené změny a vrátit se do aplikace?')) return;
  returnButton.disabled = true;
  try {
    const response = await fetch('/api/editor', { method: 'DELETE' });
    if (!response.ok) throw new Error(await response.text());
    dirty = false;
    document.querySelector('.workspace').inert = true;
    document.querySelector('.toolbar').inert = true;
    modelPicker.disabled = true;
    saveState.textContent = 'Editor byl zavřen — vraťte se do aplikace. Tuto kartu můžete zavřít.';
  } catch (error) {
    saveState.textContent = `Návrat se nezdařil: ${translate(error.message)}`;
    returnButton.disabled = false;
  }
});

const canvas = modeler.get('canvas');
document.querySelector('#zoom-in').addEventListener('click', () => canvas.zoom(canvas.zoom() + 0.2));
document.querySelector('#zoom-out').addEventListener('click', () => canvas.zoom(Math.max(0.2, canvas.zoom() - 0.2)));
document.querySelector('#zoom-fit').addEventListener('click', () => canvas.zoom('fit-viewport'));

window.addEventListener('beforeunload', (event) => {
  if (dirty) {
    event.preventDefault();
    event.returnValue = '';
  }
});
