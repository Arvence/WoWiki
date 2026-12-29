import { createServer } from 'node:http'

createServer(async (request, response) => {
  if (request.method === 'GET' && request.url === '/health') {
    response.end('ok')
    return
  }

  if (request.method !== 'POST' || request.url !== '/api/chat') {
    response.writeHead(404).end()
    return
  }

  try {
    const requestBody = await Array.fromAsync(request)
    const chat = JSON.parse(Buffer.concat(requestBody).toString('utf8'))
    const userMessage = chat.messages.find((message) => message.role === 'user').content
    const { question, records } = JSON.parse(userMessage.slice('<data>\n'.length, -'\n</data>'.length))
    if (question === 'What level is Deadmines, and which bosses are there?') {
      const dungeon = records.find((record) => record.sourceId === 'dungeons:1')
      if (!dungeon || dungeon.fields.levelRange !== '18-23' || !dungeon.fields.bosses.includes('Edwin VanCleef')) throw new Error('Deadmines evidence is missing.')
      const claims = ['levelRange', 'bosses'].map((field) => ({ sourceId: dungeon.sourceId, field, value: dungeon.fields[field] }))
      sendSelection(response, { status: 'answered', clarification: 'none', claims })
      return
    }
    const warrior = records.find((record) => record.sourceId === 'classes:1')
    if (!warrior || warrior.fields.resource !== 'Rage') throw new Error('Warrior evidence is missing.')

    const selection = question === 'What resource does Warrior use?'
      ? { status: 'answered', clarification: 'none', claims: [{ sourceId: warrior.sourceId, field: 'resource', value: warrior.fields.resource }] }
      : { status: 'insufficient_evidence', clarification: 'none', claims: [] }
    sendSelection(response, selection)
  } catch {
    response.writeHead(400).end()
  }
}).listen(15434, '127.0.0.1')

function sendSelection(response, selection) {
  response.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify({
    done: true, done_reason: 'stop', message: { content: JSON.stringify(selection) }, prompt_eval_count: 200,
  }))
}
