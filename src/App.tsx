import { useCallback, useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { airflowOptions, desiredState, energyWindow, fanOptions, fanValue, features, modes, sleepOptions } from './protocol'
import type { Command, EnergyDay, Unit } from './protocol'
import './App.css'

const zone = Intl.DateTimeFormat().resolvedOptions().timeZone
const sample: Unit = {
  id: 'example', name: 'Living room', model: 'Split AC', productKey: '', online: true, supported: true,
  indoor: 27, outdoor: 31, min: 16, max: 30,
  state: { powerSwitch: 1, targetTemperature: 24, workMode: 1, windSpeed: 0, verticalDirection: 1, horizontalDirection: 11, sleep: 0, ECO: 0, healthy: 0, screen: 1, beepSwitch: 1 },
}
const examples = [sample, { ...sample, id: 'bedroom', name: 'Bedroom', indoor: 26, state: { ...sample.state, powerSwitch: 0, targetTemperature: 23 } }]
const sampleUsage = [2.1, 3.6, 2.8, 4.9, 3.8, 4.3, 2.7]
const message = (error: unknown) => error instanceof Error ? error.message : 'Something went wrong.'
const temperature = (value: number | null | undefined) => value == null ? '—' : value + '°'
const usage = (value: number | null | undefined) => value == null ? '—' : value.toFixed(2)

class ApiError extends Error {
  status: number
  constructor(error: string, status: number) { super(error); this.status = status }
}

async function api<T>(path: string, payload?: object): Promise<T> {
  const response = await fetch('/api/' + path, payload === undefined ? undefined : {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(payload),
  })
  const data = await response.json()
  if (!response.ok) throw new ApiError(data.error ?? 'The request failed.', response.status)
  return data
}

function Choice({ title, value, options, disabled, onChange }: {
  title: string; value: number | undefined; options: readonly (readonly [number, string])[];
  disabled: boolean; onChange: (value: number) => void;
}) {
  if (!options.length) return null
  return <label className="choice">{title}
    <select value={options.some(([id]) => id === value) ? value : ''} disabled={disabled} onChange={(event) => onChange(Number(event.target.value))}>
      <option value="" disabled>Choose an option</option>
      {options.map(([id, label]) => <option key={id} value={id}>{label}</option>)}
    </select>
  </label>
}

function Energy({ days, error }: { days: EnergyDay[]; error: string }) {
  const total = days.length === 7 && days.every((day) => day.kWh !== null) ? days.reduce((sum, day) => sum + (day.kWh ?? 0), 0) : null
  const max = Math.max(1, ...days.map((day) => day.kWh ?? 0))
  return <section className="panel energy">
    <h2>Electricity</h2>
    <p className="muted">Daily use over the last 7 days</p>
    <div className="metrics">{[['Today', days.at(-1)?.kWh], ['Yesterday', days.at(-2)?.kWh], ['7-day total', total]].map(([label, value]) =>
      <div key={label}><span>{label}</span><strong>{usage(value as number | null | undefined)} <small>kWh</small></strong></div>,
    )}</div>
    {error ? <p role="status" className="muted">{error}</p> : days.length ? <div className="chart">
      {days.map((day) => <div key={day.date} className="column" title={day.date + ' · ' + (day.kWh === null ? 'No reading' : usage(day.kWh) + ' kWh')} aria-label={day.label + ', ' + (day.kWh === null ? 'no reading' : usage(day.kWh) + ' kWh')}>
        <div className="bar-track">{day.kWh !== null && <div className="bar" style={{ height: Math.max(3, day.kWh / max * 100) + '%' }} />}</div>
        <span>{day.label}</span>
      </div>)}
    </div> : <p role="status" className="muted">Loading usage…</p>}
  </section>
}

export default function App() {
  const [view, setView] = useState<'loading' | 'login' | 'demo' | 'live'>('loading')
  const [units, setUnits] = useState<Unit[]>([])
  const [loaded, setLoaded] = useState(false)
  const [chosen, setChosen] = useState('')
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [energy, setEnergy] = useState<EnergyDay[]>([])
  const [energyError, setEnergyError] = useState('')
  const [reload, setReload] = useState(0)
  const unit = units.find(({ id }) => id === chosen) ?? units[0]
  const id = unit?.id
  const powered = unit?.state.powerSwitch === 1
  const ready = !!unit?.supported && unit.online && !busy

  useEffect(() => {
    let active = true
    api('session').then(() => { if (active) setView('live') }, () => { if (active) setView('login') })
    return () => { active = false }
  }, [])

  const handleError = useCallback((error: unknown) => {
    if (error instanceof ApiError && error.status === 401) {
      setView('login')
      setUnits([])
      setLoaded(false)
    }
    setNotice(message(error))
  }, [])

  useEffect(() => {
    if (view !== 'live' || busy) return
    let active = true
    const refresh = () => {
      if (document.hidden) return
      api<Unit[]>('devices').then((next) => { if (active) { setUnits(next); setLoaded(true) } }, (error) => { if (active) handleError(error) })
    }
    refresh()
    const timer = window.setInterval(refresh, 30_000)
    document.addEventListener('visibilitychange', refresh)
    return () => { active = false; clearInterval(timer); document.removeEventListener('visibilitychange', refresh) }
  }, [view, busy, reload, handleError])

  useEffect(() => {
    if (!id || view !== 'live') return
    let active = true
    const query = new URLSearchParams({ id, zone })
    api<EnergyDay[]>('energy?' + query).then(
      (days) => { if (active) { setEnergy(days); setEnergyError(days.every((day) => day.kWh === null) ? 'No readings for the last 7 days.' : '') } },
      (error) => { if (active) setEnergyError(message(error)) },
    )
    return () => { active = false }
  }, [id, view, reload])

  async function signIn(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const input = Object.fromEntries(new FormData(form))
    setBusy(true)
    setNotice('')
    try {
      await api('login', input)
      form.reset()
      setView('live')
    } catch (error) { setNotice(message(error)) }
    finally {
      const password = form.elements.namedItem('password')
      if (password instanceof HTMLInputElement) password.value = ''
      setBusy(false)
    }
  }

  async function signOut() {
    setBusy(true)
    setNotice('')
    try {
      if (view === 'live') await api('logout', {})
      setUnits([])
      setLoaded(false)
      setChosen('')
      setEnergy([])
      setEnergyError('')
      setView('login')
    } catch (error) { handleError(error) }
    finally { setBusy(false) }
  }

  async function command(key: string, value: number) {
    if (!unit || busy) return
    setNotice('')
    setBusy(true)
    try {
      const input: Command = { key, value }
      if (view === 'demo') {
        const patch = desiredState(unit, input)
        setUnits((current) => current.map((item) => item.id === id ? { ...item, state: { ...item.state, ...patch } } : item))
      } else {
        const result = await api<{ unit: Unit; confirmed: boolean }>('control', { id, ...input })
        setUnits((current) => current.map((item) => item.id === id ? result.unit : item))
        if (!result.confirmed) setNotice('TCL has yet to confirm the change. Check the displayed state or refresh.')
      }
    } catch (error) { handleError(error) }
    finally { setBusy(false) }
  }

  const connected = view === 'live' || view === 'demo'
  const target = unit?.state.targetTemperature
  return <>
    <header className="top"><div className="top-inner">
      <div className="brand"><span className="brand-icon" aria-hidden="true">❄</span>TCLimate <small>WEB</small></div>
      {connected && <div className="top-actions">
        {view === 'demo' && <span className="demo">Demo mode</span>}
        {view === 'live' && <button className="quiet" type="button" disabled={busy} onClick={() => { setNotice(''); setReload((value) => value + 1) }}>Refresh</button>}
        <button className="quiet" type="button" disabled={busy} onClick={() => void signOut()}>{view === 'demo' ? 'Exit demo' : 'Sign out'}</button>
      </div>}
    </div></header>
    <main className={connected ? 'workspace' : 'landing'}>
      {view === 'loading' && <p role="status">Checking your session…</p>}
      {view === 'login' && <section className="panel login">
        <div className="eyebrow">TCL HOME</div>
        <h1>Climate control</h1>
        <p className="muted">Sign in to manage the air conditioners already paired with your TCL Home account.</p>
        <form onSubmit={signIn}>
          <label className="choice">Account region<select name="region"><option value="singapore">Pakistan / Singapore</option><option value="europe">Europe</option><option value="usa">United States</option></select></label>
          <label className="choice">Email<input name="email" type="email" autoComplete="username" required /></label>
          <label className="choice">TCL Home password<input name="password" type="password" autoComplete="current-password" required /></label>
          <button className="primary" type="submit" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}</button>
        </form>
        {notice && <p className="notice" role="status">{notice}</p>}
        <button className="quiet demo-link" disabled={busy} onClick={() => { setUnits(examples); setNotice(''); setView('demo') }}>Explore demo</button>
      </section>}
      {connected && <>
        <div className="page-heading"><div><div className="eyebrow">CLIMATE CONTROL</div><h1>Your air conditioners</h1></div>
          {units.length > 0 && <label className="choice unit-picker">Air conditioner<select value={id} disabled={busy} onChange={(event) => { setChosen(event.target.value); setEnergy([]); setEnergyError(''); setNotice('') }}>
            {units.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
          </select></label>}
        </div>
        {notice && <p className="notice" role="status">{notice}</p>}
        {!unit && <section className="panel"><p role="status">{notice ? 'Device loading failed. Use Refresh to try again.' : loaded ? 'No paired air conditioners. Add a unit in TCL Home, then refresh.' : 'Looking for paired air conditioners…'}</p></section>}
        {unit && <div className="dashboard">
          <section className="panel thermostat">
            <div className="thermostat-header"><div><h2>{unit.name}</h2><p className="muted">{unit.model}</p></div>
              <button className={'power' + (powered ? ' on' : '')} aria-label="AC power" aria-pressed={powered} disabled={!ready} onClick={() => void command('powerSwitch', powered ? 0 : 1)}><span aria-hidden="true">⏻</span></button>
            </div>
            <div className="status"><span className={unit.online ? 'dot online' : 'dot'} />{unit.online ? powered ? 'On' : unit.state.powerSwitch === 0 ? 'Off' : 'Online' : 'Offline'}</div>
            <div className="dial">
              <div className="dial-reading"><span>SET TEMPERATURE</span><strong>{temperature(target)}</strong><small>CELSIUS</small></div>
            </div>
            <div className="steps">
              <button aria-label="Decrease temperature" disabled={!ready || !powered || target === undefined || target <= unit.min} onClick={() => void command('targetTemperature', (target ?? 0) - 1)}>−</button>
              <span>{unit.min}–{unit.max} °C</span>
              <button aria-label="Increase temperature" disabled={!ready || !powered || target === undefined || target >= unit.max} onClick={() => void command('targetTemperature', (target ?? 0) + 1)}>+</button>
            </div>
            <div className="metrics sensors"><div><span>Indoor</span><strong>{temperature(unit.indoor)}</strong></div><div><span>Outdoor</span><strong>{temperature(unit.outdoor)}</strong></div></div>
            {unit.issue && <p className="muted">{unit.issue}</p>}
          </section>
          <section className="panel controls">
            <h2>AC settings</h2>
            <p className="muted">{busy ? 'Applying settings…' : powered ? 'Mode, airflow and device preferences' : 'Turn on the AC to adjust its settings.'}</p>
            {unit.state.workMode !== undefined && <fieldset disabled={!ready || !powered}><legend>Operating mode</legend>
              <div className="modes">{modes.map((mode, index) => <button key={mode} aria-pressed={unit.state.workMode === index} onClick={() => void command('workMode', index)}>{mode}</button>)}</div>
            </fieldset>}
            <div className="choices">
              <Choice title="Fan speed" value={fanValue(unit)} options={fanOptions(unit)} disabled={!ready || !powered || unit.state.workMode === 2} onChange={(value) => void command('fan', value)} />
              {(['vertical', 'horizontal'] as const).map((axis) => <Choice key={axis} title={axis === 'vertical' ? 'Vertical airflow' : 'Horizontal airflow'} value={unit.state[axis + 'Direction']} options={airflowOptions(unit, axis)} disabled={!ready || !powered} onChange={(value) => void command(axis + 'Direction', value)} />)}
              <Choice title="Sleep" value={unit.state.sleep} options={sleepOptions.some(([option]) => option === unit.state.sleep) ? sleepOptions : []} disabled={!ready || !powered || ![1, 4].includes(unit.state.workMode ?? -1)} onChange={(value) => void command('sleep', value)} />
            </div>
            <div className="features">{Object.entries(features).map(([key, label]) => [0, 1].includes(unit.state[key] ?? -1) && <label key={key}>
              <span>{label}</span><input type="checkbox" role="switch" checked={unit.state[key] === 1} disabled={!ready || !powered || (key === 'ECO' && unit.state.workMode !== 1 && unit.state[key] !== 1)} onChange={(event) => void command(key, Number(event.target.checked))} />
            </label>)}</div>
          </section>
          <Energy days={view === 'demo' ? energyWindow(zone).map((day, index) => ({ ...day, kWh: sampleUsage[index] })) : energy} error={energyError} />
        </div>}
      </>}
    </main>
  </>
}

