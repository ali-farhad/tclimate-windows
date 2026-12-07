import { randomUUID } from 'node:crypto'
import type { IncomingMessage, ServerResponse } from 'node:http'
import type { Plugin } from 'vite'
import { accounts, Cloud } from './cloud.ts'

const ttl = 4 * 60 * 60_000
type Session = { cloud: Cloud; used: number; pending: Promise<unknown> }
const sessions = new Map<string, Session>()
const cleanup = setInterval(() => {
  for (const [id, session] of sessions) if (Date.now() - session.used > ttl) sessions.delete(id)
}, 60_000)
cleanup.unref()

async function body(req: IncomingMessage) {
  const chunks: Buffer[] = []
  let size = 0
  for await (const chunk of req.iterator({ destroyOnReturn: false })) {
    size += chunk.length
    if (size > 8192) throw new Error('The request is too large.')
    chunks.push(chunk)
  }
  try { return JSON.parse(Buffer.concat(chunks).toString()) } catch { throw new Error('Invalid request.') }
}

async function api(req: IncomingMessage, res: ServerResponse, next: () => void) {
  const [path] = (req.url ?? '').split('?')
  if (!path.startsWith('/api/')) return next()
  const send = (code: number, value: unknown) => {
    res.writeHead(code, { 'content-type': 'application/json', 'cache-control': 'no-store' })
    res.end(JSON.stringify(value))
  }
  const host = req.headers.host ?? ''
  if (!/^(localhost|127\.0\.0\.1|\[::1\])(?::[0-9]+)?$/.test(host) ||
      (req.headers.origin && req.headers.origin !== 'http://' + host) ||
      (req.method === 'POST' && req.headers.origin !== 'http://' + host)) {
    return send(403, { error: 'Open this app from localhost.' })
  }
  const token = /(?:^|;\s*)tcl_session=([a-f0-9-]+)/.exec(req.headers.cookie ?? '')?.[1] ?? ''
  const cookie = 'tcl_session='
  const options = '; Path=/api; HttpOnly; SameSite=Strict; Max-Age='
  try {
    if (path === '/api/logout' && req.method === 'POST') {
      sessions.delete(token)
      res.setHeader('set-cookie', cookie + options + '0')
      return send(200, {})
    }
    if (path === '/api/login' && req.method === 'POST') {
      const { email, password, region } = await body(req)
      if (typeof email !== 'string' || !email.trim() || typeof password !== 'string' || !password || typeof region !== 'string' || !Object.hasOwn(accounts, region)) throw new Error('Enter your TCL email, password and account region.')
      const cloud = new Cloud(email.trim(), password, region as keyof typeof accounts)
      await cloud.login()
      sessions.delete(token)
      const id = randomUUID()
      sessions.set(id, { cloud, used: Date.now(), pending: Promise.resolve() })
      res.setHeader('set-cookie', cookie + id + options + ttl / 1000)
      return send(200, {})
    }
    const session = sessions.get(token)
    if (!session || Date.now() - session.used > ttl) return send(401, { error: 'Sign in to your TCL Home account.' })
    session.used = Date.now()
    res.setHeader('set-cookie', cookie + token + options + ttl / 1000)
    if (path === '/api/session' && req.method === 'GET') return send(200, {})
    const url = new URL(req.url!, 'http://' + host)
    const queue = async (operation: () => Promise<unknown>) => {
      const task = session.pending.then(operation)
      session.pending = task.catch(() => undefined)
      return send(200, await task)
    }
    if (path === '/api/devices' && req.method === 'GET') return await queue(() => session.cloud.devices())
    if (path === '/api/energy' && req.method === 'GET') {
      const id = url.searchParams.get('id') ?? ''
      const zone = url.searchParams.get('zone') ?? 'UTC'
      try { new Intl.DateTimeFormat('en', { timeZone: zone }) } catch { return send(400, { error: 'Invalid time zone.' }) }
      return await queue(() => session.cloud.energy(id, zone))
    }
    if (path === '/api/control' && req.method === 'POST') {
      const { id, key, value } = await body(req)
      if (typeof id !== 'string' || typeof key !== 'string' || typeof value !== 'number') throw new Error('Invalid AC command.')
      return await queue(() => session.cloud.command(id, { key, value }))
    }
    send(404, { error: 'Unknown endpoint.' })
  } catch (error) {
    // Publish only application messages. Runtime errors may contain upstream data.
    const message = error instanceof Error && error.constructor === Error ? error.message : 'The request could not be completed.'
    send(400, { error: message })
  }
}

export function tclApi(): Plugin {
  return {
    name: 'tcl-home-api',
    configureServer(server) { server.middlewares.use(api) },
    configurePreviewServer(server) { server.middlewares.use(api) },
  }
}
