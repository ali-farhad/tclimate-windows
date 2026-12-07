import { createHash, createHmac, randomUUID } from 'node:crypto'
import { desiredState, energyWindow } from '../src/protocol.ts'
import type { Command, Unit } from '../src/protocol.ts'

export const accounts = { singapore: 'sg.account.tcl.com', europe: 'pa.account.tcl.com', usa: 'us.account.tcl.com' }
const appId = 'wx6e1af3fa84fbe523'
const hash = (value: string, algorithm = 'sha256') => createHash(algorithm).update(value).digest('hex')
const md5 = (value: string) => hash(value, 'md5')
const hmac = (key: string | Buffer, value: string) => createHmac('sha256', key).update(value).digest()
const encode = (value: string) => encodeURIComponent(value).replace(/[!'()*]/g, (char) => '%' + char.charCodeAt(0).toString(16).toUpperCase())
const num = (value: unknown) => typeof value === 'number' || typeof value === 'boolean' || (typeof value === 'string' && value.trim()) ? Number(value) : NaN
const temp = (value: unknown) => Number.isFinite(num(value)) && num(value) !== -1 ? num(value) : null
const limit = (value: unknown, lo: number, hi: number, fallback: number) => Number.isInteger(num(value)) && num(value) >= lo && num(value) <= hi ? num(value) : fallback

function trusted(value: string) {
  const url = new URL(value)
  if (url.protocol !== 'https:' || !url.hostname.endsWith('.tcljd.com') || url.username || url.password || url.port) throw new Error('TCL returned an unsupported service address.')
  return url.origin + url.pathname.replace(/\/$/, '')
}

async function request(url: string, options: RequestInit, checkCode = true) {
  let response: Response
  try {
    response = await fetch(url, { ...options, redirect: 'error', signal: AbortSignal.timeout(25000) })
  } catch {
    throw new Error('Could not reach TCL’s cloud services. Check the server’s internet connection.')
  }
  if (!response.ok) throw new Error('The cloud service returned HTTP ' + response.status + '.')
  const body = await response.text()
  let data
  try { data = body ? JSON.parse(body) : {} } catch { throw new Error('The cloud service returned an unreadable response.') }
  if (checkCode && Number.isFinite(num(data?.code)) && ![0, 1, 200].includes(num(data.code))) throw new Error('TCL declined the request (code ' + num(data.code) + ').')
  return data
}

function json(url: string, body: object, headers: Record<string, string> = {}) {
  return request(url, { method: 'POST', body: JSON.stringify(body), headers: { 'content-type': 'application/json; charset=UTF-8', 'user-agent': 'Android', ...headers } })
}

type Thing = { device_id?: string; deviceId?: string; device_name?: string; deviceName?: string; nick_name?: string; nickName?: string; category?: string; is_online?: unknown; isOnline?: unknown; productKey?: string; product_key?: string }

export class Cloud {
  private username = ''
  private country = ''
  private sso = ''
  private access = ''
  private region = ''
  private cloud = ''
  private device = ''
  private started = 0
  private credentials?: { key: string; secret: string; token: string; expires: number }
  private loginInput: { email: string; passwordHash: string; account: keyof typeof accounts }
  private things = new Map<string, Thing>()

  constructor(email: string, password: string, account: keyof typeof accounts) {
    this.loginInput = { email, passwordHash: md5(password), account }
  }

  async login() {
    const { email, passwordHash, account } = this.loginInput
    const auth = await json('https://' + accounts[account] + '/account/login?clientId=54148614', {
      equipment: 2, password: passwordHash, osType: 1, username: email, clientVersion: '4.8.1', osVersion: '6.0',
      deviceModel: 'AndroidAndroid SDK built for x86', captchaRule: 2, channel: 'app',
    }, { th_platform: 'android', th_version: '4.8.1', th_appbulid: '830' })
    if (num(auth.status) !== 1 || !auth.token || !auth.user?.username) throw new Error('TCL rejected the sign-in. Check your TCL Home password and account region.')
    this.sso = auth.token
    this.username = auth.user.username
    this.country = auth.user.countryAbbr ?? auth.user.country_abbr ?? ''
    const { data } = await json('https://prod-center.aws.tcljd.com/v3/global/cloud_url_get', { ssoId: this.username, ssoToken: this.sso })
    if (!/^[a-z]{2}-[a-z]+-[0-9]+$/.test(data?.cloud_region)) throw new Error('This TCL account region is unavailable.')
    this.region = data.cloud_region
    this.cloud = trusted(data.cloud_url)
    this.device = trusted(data.device_url)
    await this.refresh()
    this.started = Date.now()
  }

  private async refresh() {
    const { data } = await json(this.cloud + '/v3/auth/refresh_tokens', { userId: this.username, ssoToken: this.sso, appId })
    const access = data?.saas_token ?? data?.saasToken
    const token = data?.cognito_token ?? data?.cognitoToken
    if (!access || typeof token !== 'string' || token.split('.').length !== 3) throw new Error('TCL could not start a cloud session.')
    let identity: string
    try { identity = JSON.parse(Buffer.from(token.split('.')[1], 'base64url').toString()).sub } catch { throw new Error('TCL returned an unreadable session token.') }
    if (!identity) throw new Error('TCL did not provide an AWS identity.')
    const { Credentials: aws } = await json('https://cognito-identity.' + this.region + '.amazonaws.com/', {
      IdentityId: identity, Logins: { 'cognito-identity.amazonaws.com': token },
    }, { 'x-amz-target': 'AWSCognitoIdentityService.GetCredentialsForIdentity', 'content-type': 'application/x-amz-json-1.1' })
    if (!aws?.AccessKeyId || !aws.SecretKey || !aws.SessionToken || !Number.isFinite(num(aws.Expiration))) throw new Error('Could not obtain temporary device credentials.')
    this.access = access
    this.credentials = { key: aws.AccessKeyId, secret: aws.SecretKey, token: aws.SessionToken, expires: num(aws.Expiration) * 1000 }
  }

  private async ensureSession() {
    if (Date.now() - this.started > 45 * 60_000) await this.login()
    else if (!this.credentials || this.credentials.expires - Date.now() < 120_000) await this.refresh()
  }

  private signed(path: string, method = 'GET', payload?: object) {
    const aws = this.credentials!
    const url = new URL('https://data-ats.iot.' + this.region + '.amazonaws.com/' + path)
    const timestamp = new Date().toISOString().replace(/[-:]|\.\d{3}/g, '')
    const day = timestamp.slice(0, 8)
    const headers: Record<string, string> = { host: url.host, 'x-amz-date': timestamp, 'x-amz-security-token': aws.token }
    const body = payload === undefined ? undefined : JSON.stringify(payload)
    if (body !== undefined) headers['content-type'] = 'application/json'
    const keys = Object.keys(headers).sort()
    const signed = keys.join(';')
    const query = Array.from(url.searchParams, ([key, value]) => encode(key) + '=' + encode(value)).sort().join('&')
    const canonical = [method, url.pathname.split('/').map(encode).join('/'), query,
      keys.map((key) => key + ':' + headers[key] + '\n').join(''), signed, hash(body ?? '')].join('\n')
    const scope = day + '/' + this.region + '/iotdata/aws4_request'
    const signingKey = hmac(hmac(hmac(hmac('AWS4' + aws.secret, day), this.region), 'iotdata'), 'aws4_request')
    const signature = hmac(signingKey, ['AWS4-HMAC-SHA256', timestamp, scope, hash(canonical)].join('\n')).toString('hex')
    headers.authorization = 'AWS4-HMAC-SHA256 Credential=' + aws.key + '/' + scope + ', SignedHeaders=' + signed + ', Signature=' + signature
    return request(url.href, { method, body, headers })
  }

  private headers(nonce: string) {
    const timestamp = String(Date.now())
    return { accesstoken: this.access, 'accept-language': 'en', timestamp, nonce, sign: md5(timestamp + nonce + this.access) }
  }

  private async discover() {
    await this.ensureSession()
    const { data } = await json(this.device + '/v3/user/get_things', {}, {
      platform: 'android', appversion: '5.4.1', thomeversion: '4.8.1', ...this.headers(randomUUID().replaceAll('-', '').slice(0, 16)),
    })
    if (!Array.isArray(data)) throw new Error('TCL returned an unreadable device list.')
    this.things = new Map()
    for (const thing of data as Thing[]) {
      const id = thing.device_id ?? thing.deviceId
      if (typeof id === 'string' && id && (/ac/i.test(thing.device_name ?? thing.deviceName ?? '') || /air/i.test(thing.category ?? ''))) this.things.set(id, thing)
    }
  }

  private async unit(id: string): Promise<Unit> {
    const thing = this.things.get(id)
    if (!thing) throw new Error('This AC is no longer linked to your account.')
    const model = thing.device_name ?? thing.deviceName ?? 'Unknown model'
    const unit: Unit = {
      id, model, name: thing.nick_name || thing.nickName || model,
      productKey: thing.productKey ?? thing.product_key ?? '',
      online: num(thing.is_online ?? thing.isOnline) === 1, supported: false,
      indoor: null, outdoor: null, min: 16, max: 30, state: {},
    }
    try {
      const shadow = await this.signed('things/' + encode(id) + '/shadow')
      const raw = shadow.state?.reported ?? {}
      unit.indoor = temp(raw.currentTemperature)
      const outdoor = temp(raw.externalUnitTemperature)
      unit.outdoor = outdoor !== null && outdoor >= -40 && outdoor <= 80 ? outdoor : null
      unit.min = limit(raw.lowerTemperatureLimit, 10, 30, 16)
      unit.max = limit(raw.upperTemperatureLimit, 20, 35, 30)
      if (unit.min > unit.max) [unit.min, unit.max] = [16, 30]
      unit.supported = /^Split AC(?:-[0-9]+)?$/.test(model) && [0, 1].includes(num(raw.powerSwitch))
      if (!unit.supported) unit.issue = 'Controls are unavailable for this model or reported state.'
      unit.state = Object.fromEntries(Object.entries(raw).flatMap(([key, value]) => {
        const number = num(value)
        return Number.isInteger(number) && number >= 0 && number <= 100 ? [[key, number]] : []
      }))
    } catch {
      unit.issue = 'The cloud could not read this AC’s state.'
    }
    return unit
  }

  async devices() {
    await this.discover()
    return Promise.all(Array.from(this.things.keys(), (id) => this.unit(id)))
  }

  async command(id: string, command: Command) {
    await this.discover()
    const state = desiredState(await this.unit(id), command)
    await this.signed('topics/%24aws/things/' + encode(id) + '/shadow/update?qos=1', 'POST', {
      state: { desired: state }, clientToken: 'mobile_' + Math.floor(Date.now() / 1000),
    })
    let unit: Unit
    for (const delay of [500, 1000, 1500, 2000, 3000]) {
      await new Promise((resolve) => setTimeout(resolve, delay))
      unit = await this.unit(id)
      if (!unit.issue && Object.entries(state).every(([key, value]) => unit.state[key] === value)) return { unit, confirmed: true }
    }
    return { unit: unit!, confirmed: false }
  }

  async energy(id: string, timeZone: string) {
    const days = energyWindow(timeZone)
    await this.ensureSession()
    const thing = this.things.get(id)
    if (!thing) throw new Error('Refresh your devices before loading electricity readings.')
    const data = await request(this.device + '/v1/ac/statistics/electricity/summary?timeType=2', { headers: {
      ...this.headers(randomUUID()), platform: 'ios', appVersion: '7.4.5', thomeversion: '7.0.5',
      ssoToken: this.sso, appId, appPackageName: 'com.tcl.tclhome', countryCode: this.country,
      timeZone, deviceId: id, productKey: thing.productKey ?? thing.product_key ?? '',
    } }, false)
    if (num(data.code) !== 0) throw new Error('Electricity statistics are unavailable from TCL for this AC.')
    for (const month of data.data?.ecoDetails ?? []) {
      for (const reading of month.dataList ?? []) {
        const day = days.find((item) => item.date === reading.time)
        const value = num(reading.totalElectricity ?? reading.electricity)
        if (day && Number.isFinite(value) && value >= 0) day.kWh = value
      }
    }
    return days
  }
}
