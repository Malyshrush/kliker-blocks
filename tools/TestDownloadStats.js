const fs = require('fs');
const vm = require('vm');
const path = require('path');
const script = fs.readFileSync(path.resolve(__dirname, '../../site/docs/download-stats.js'), 'utf8');
async function check(release, expected, englishExpected = expected) {
  const elements = {
    'download-count-x64': {textContent: ''}, 'download-count-x86': {textContent: ''},
    'download-installer-x64': {href: 'https://github.com/Malyshrush/kliker-blocks/releases/download/v1.3.4/KlikerBlocks-Setup-1.3.4-x64.exe'}
  };
  let observer;
  const document = {documentElement: {lang: 'ru'}, getElementById: id => elements[id]};
  const context = {document, Intl, Number, fetch: async () => ({ok:true,json:async()=>release}),
    MutationObserver: class {constructor(fn){observer=fn} observe(){}}, setInterval() {}};
  vm.createContext(context); vm.runInContext(script, context);
  await new Promise(resolve => setImmediate(resolve));
  if (!elements['download-count-x64'].textContent.includes(expected)) throw Error('Russian counter is wrong');
  document.documentElement.lang = 'en'; observer();
  if (!elements['download-count-x64'].textContent.includes(englishExpected)) throw Error('English counter is wrong');
}
const asset = (name, count) => ({name, download_count:count});
const release = {tag_name:'v1.3.4', assets:[asset('KlikerBlocks-Setup-1.3.4-x64.exe',2),asset('KlikerBlocks-Portable-1.3.4-x64.zip',3),asset('KlikerBlocks-Setup-1.3.4-x86.exe',1),asset('KlikerBlocks-Portable-1.3.4-x86.zip',4)]};
(async () => {await check(release, '5'); await check({...release, tag_name:'v1.3.5'}, 'недоступна', 'unavailable'); console.log('Download counters: aggregation, localization and version mismatch passed.');})().catch(error => {console.error(error.message);process.exit(1)});
