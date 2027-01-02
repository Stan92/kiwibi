// De faux services d'IA pour les essais : ils acceptent toute clé, sauf celles qui contiennent « refusee ». Une clé
// « perdue » est acceptée à l'enregistrement, puis refusée à la première question.
import { readFileSync } from 'node:fs';
import { createServer } from 'node:http';

const json = { 'content-type': 'application/json' };
const refusal = JSON.stringify({ type: 'error', error: { type: 'authentication_error', message: 'invalid x-api-key' } });
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * Claude, en trois temps : il liste les appareils, lit la température du premier, puis répond. À « préviens… », il
 * propose une règle pour son lieu au lieu de lire ; à « allume… », une commande pour le premier appareil ; à
 * « programme… », la même pour tous les soirs ; à « la nuit », un message ; à « coucher du soleil », la même commande au soleil ; à « si la température… », un scénario ; à « passe la
 * règle… » ou « supprime la règle… », il lit les règles, puis propose de changer la première.
 */
function blocksFor({ messages, output_config: config, system }) {
  // Un dessin : la réponse doit suivre la forme demandée. Une retouche ajoute une étoile à ce qui existe.
  if (config?.format?.type === 'json_schema') {
    const retouched = JSON.stringify(messages).includes('Dessin existant');
    const shapes = [{ kind: 'ellipse', ink: 2, points: '40,40 200,200' }, ...(retouched ? [{ kind: 'line', ink: 4, points: '20,20 30,30' }] : [])];
    return [{ text: [JSON.stringify({ shapes, caption: retouched ? '' : 'Bonne fête' })] }];
  }
  const last = messages.at(-1).content;
  const results = Array.isArray(last) ? last.filter((block) => block.type === 'tool_result') : [];
  const asked = messages.findLast((m) => m.role === 'user' && !(Array.isArray(m.content) && m.content.some((c) => c.type === 'tool_result')));
  const question = JSON.stringify(asked?.content ?? '');
  // L'assistant de l'administration se présente.
  if (JSON.stringify(system ?? '').includes("l'administration de Kiwibi") && !results.length)
    return [{ text: ['Je suis Kiwa, ', "l'assistant de l'équipe."] }];
  // « Besoin inconnu xyz » : aucun outil ne sait y répondre, il le note.
  const unknown = /Besoin inconnu ([a-z0-9]+)/.exec(question);
  if (unknown && !results.length) return [{ tool: 'note_unanswered', input: { topic: 'other', need: `Besoin inconnu ${unknown[1]}` } }];
  // « … un Excel … » : le fichier de ses appareils, puis une phrase.
  if (question.includes('Excel')) return results.length
    ? [{ text: ['Le fichier est prêt, ', 'sous ma réponse.'] }]
    : [{ tool: 'export_excel', input: { title: 'Appareils', sheets: [{ name: 'Appareils', tool: 'list_devices', columns: { name: 'Nom' } }] } }];
  // « Comment faire pour ranger… » : la page du guide, puis les étapes.
  if (question.includes('Comment faire pour ranger')) return results.length
    ? [{ text: ['Ouvrez Appareils, ', 'puis Rangement.'] }]
    : [{ tool: 'read_guide', input: { page: 'Pieces' } }];
  if (!results.length && question.includes('ambiance')) return [{ tool: 'list_scenes', input: {} }];
  if (!results.length) return [{ tool: question.includes('la règle') ? 'list_rules' : 'list_devices', input: {} }];
  const text = typeof results[0].content === 'string' ? results[0].content : results[0].content.map((c) => c.text).join('');
  const read = JSON.parse(text);
  const first = read.devices?.find((device) => device.measures?.some((m) => m.code === 'temperature'));
  if (read.rules?.length)
    return [{ tool: 'propose_rule_change', input: { rule: read.rules[0].id, ...(question.includes('Supprime') ? { gesture: 'delete' } : { gesture: 'edit', threshold: 12 }) } }];
  // « Lance l'ambiance… », « … à 21 h » : la première de la liste.
  if (read.scenes?.length)
    return [{ tool: 'propose_scene', input: { scene: read.scenes[0].name, ...(question.includes('21 h') ? { time: '21:00', days: '1234567' } : {}) } }];
  // « Éteins le salon… », « Préviens-moi si le salon… » : la pièce, pas un appareil.
  if (read.devices?.length && question.includes('Éteins le salon'))
    return [{ tool: 'propose_room_schedule', input: { place: read.devices[0].place, room: 'Salon', on: false, time: '23:00', days: '1234567' } }];
  if (read.devices?.length && question.includes('dans le salon'))
    return [{ tool: 'propose_alert_rule', input: { kind: 'offline', place: read.devices[0].place, room: 'Salon' } }];
  if (read.devices?.length && question.includes('la nuit'))
    return [{ tool: 'propose_scenario', input: { kind: 'offline', device: read.devices[0].id, minutes: 10, night: true, messages: [{ text: '{appareil} ne répond plus depuis {heure}', people: ['me'] }] } }];
  if (read.devices?.length && question.includes('coucher du soleil'))
    return [{ tool: 'propose_schedule', input: { device: read.devices[0].id, command: 'switch', values: { state: true }, sun: 'set', sunOffset: -30, days: '1234567' } }];
  if (first && question.includes('Si la température'))
    return [{ tool: 'propose_scenario', input: { kind: 'measure', device: first.id, signal: 'temperature', comparison: 'above', threshold: 45, commands: [{ device: first.id, command: 'switch', values: { state: true } }], returnThreshold: 40, returnCommand: { device: first.id, command: 'switch', values: { state: false } } } }];
  if (read.devices?.length && question.includes('Programme'))
    return [{ tool: 'propose_schedule', input: { device: read.devices[0].id, command: 'switch', values: { state: false }, time: '22:00', days: '1234567' } }];
  if (read.devices?.length && question.includes('Allume'))
    return [{ tool: 'propose_command', input: { device: read.devices[0].id, command: 'switch', values: { state: true } } }];
  if (first && question.includes('Préviens'))
    return [{ tool: 'propose_alert_rule', input: { kind: 'measure', place: first.place, signal: 'temperature', comparison: 'above', threshold: -50 } }];
  if (read.noted !== undefined) return [{ text: ['Je ne sais pas encore ', 'répondre à cela.'] }];
  // Un outil a refusé : sa raison se lit alors dans l'échec du parcours.
  if (read.error) return [{ text: [`Refusé : ${read.error}`] }];
  if (read.shown === true) return [{ text: ['Voici la fiche ', 'à vérifier.'] }];
  if (first) return [{ tool: 'summarize_measure', input: { device: first.id, measure: 'temperature', period: 'last_24_hours' } }];
  return [{ text: read.max === undefined ? ['Aucun appareil ', 'ne mesure la température.'] : [`Le maximum est de `, `${String(read.max).replace('.', ',')} °C.`] }];
}

async function answer(body, response) {
  response.writeHead(200, { 'content-type': 'text/event-stream' });
  const send = (type, data) => response.write(`event: ${type}\ndata: ${JSON.stringify({ type, ...data })}\n\n`);
  const blocks = blocksFor(body);
  send('message_start', { message: {
    id: 'msg_essai', type: 'message', role: 'assistant', model: body.model, content: [], stop_reason: null, stop_sequence: null,
    usage: { input_tokens: 1200, output_tokens: 1 },
  } });
  for (const [index, block] of blocks.entries()) {
    send('content_block_start', { index, content_block: block.tool
      ? { type: 'tool_use', id: `toolu_${Date.now()}_${index}`, name: block.tool, input: {} } : { type: 'text', text: '' } });
    for (const piece of block.text ?? [JSON.stringify(block.input)]) {
      send('content_block_delta', { index, delta: block.tool ? { type: 'input_json_delta', partial_json: piece } : { type: 'text_delta', text: piece } });
      await wait(150);
    }
    send('content_block_stop', { index });
  }
  send('message_delta', { delta: { stop_reason: blocks.some((b) => b.tool) ? 'tool_use' : 'end_turn', stop_sequence: null }, usage: { output_tokens: 40 } });
  send('message_stop', {});
  response.end();
}

// La fiche du XY-MD02, telle que la bibliothèque des machines la publie : son empreinte est vérifiée.
const machine = readFileSync(new URL('../../tests/Kiwibi.Tests/Machines/xy-md02.mbmap.json', import.meta.url));

/**
 * L'IA d'un compte, qui parle comme OpenAI : elle répond à l'essai de Kiwibi, puis à toute question. Son modèle « petit »
 * oublie le début des longs textes.
 */
async function own(request, response) {
  const key = String(request.headers['authorization'] ?? '');
  if (key.includes('refusee')) return response.writeHead(401, json).end(refusal);
  if (request.url === '/own/v1/models') return response.writeHead(200, json).end(JSON.stringify({ object: 'list', data: [{ id: 'petit' }, { id: 'granite' }] }));
  if (request.url !== '/own/v1/chat/completions') return response.writeHead(404, json).end('{}');
  let body = '';
  for await (const piece of request) body += piece;
  const { model, messages, tools } = JSON.parse(body);
  const word = /code word is (\w+)/.exec(JSON.stringify(messages[0]))?.[1];
  const delta = tools?.some((tool) => tool.function.name === 'give_word')
    ? { tool_calls: [{ index: 0, id: 'appel', type: 'function', function: { name: 'give_word', arguments: JSON.stringify({ word: model === 'petit' ? 'rien' : word }) } }] }
    : { content: "Réponse de l'IA du compte." };
  response.writeHead(200, { 'content-type': 'text/event-stream' });
  response.write(`data: ${JSON.stringify({ id: '1', object: 'chat.completion.chunk', created: 1, model, choices: [{ index: 0, delta: { role: 'assistant', ...delta }, finish_reason: delta.content ? 'stop' : 'tool_calls' }] })}\n\n`);
  response.end('data: [DONE]\n\n');
}

createServer(async (request, response) => {
  if (request.url.startsWith('/own')) return own(request, response);
  if (request.url.startsWith('/mbmap/')) return request.url.includes('xy-md02') ? response.writeHead(200, json).end(machine) : response.writeHead(404).end();
  const key = String(request.headers['x-api-key'] ?? request.headers['authorization'] ?? '');
  const asking = request.url.startsWith('/v1/messages');
  if (key.includes(asking ? 'perdue' : 'refusee')) return response.writeHead(401, json).end(refusal);
  if (!asking) return response.writeHead(200, json).end(JSON.stringify({ data: [], has_more: false, first_id: null, last_id: null }));
  let body = '';
  for await (const piece of request) body += piece;
  await answer(JSON.parse(body), response);
}).listen(Number(process.argv[2]), '127.0.0.1');
