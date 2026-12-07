export type Unit = {
  id: string; name: string; model: string; productKey: string;
  online: boolean; supported: boolean; issue?: string;
  indoor: number | null; outdoor: number | null; min: number; max: number;
  state: Partial<Record<string, number>>;
}
export type Command = { key: string; value: number }
export type EnergyDay = { date: string; label: string; kWh: number | null }
export const modes = ['Auto', 'Cool', 'Dry', 'Fan', 'Heat']
export const features = { ECO: 'Eco', healthy: 'Health', screen: 'Display light', beepSwitch: 'Beep' }
export const sleepOptions = [[0, 'Off'], [1, 'Standard'], [2, 'Elderly'], [3, 'Child']] as const

export function fanOptions(unit: Unit): [number, string][] {
  const state = unit.state
  const options: [number, string][] = [[0, 'Auto'], [2, 'Low'], [3, 'Medium-low'], [4, 'Medium'], [5, 'Medium-high'], [6, 'High']]
  if (sevenSpeed(unit)) return [options[0], [1, 'Speed 1'], ...options.slice(1), [7, 'Turbo']]
  if (state.windSpeed === undefined) return []
  if (state.silenceSwitch !== undefined) options.push([8, 'Quiet'])
  if (state.turbo !== undefined) options.push([7, 'Turbo'])
  return options
}

function sevenSpeed({ state }: Unit) {
  return state.windSpeed7Gear !== undefined && state.windSpeedAutoSwitch !== undefined
}

export function fanValue(unit: Unit) {
  const state = unit.state
  if (sevenSpeed(unit)) return state.windSpeedAutoSwitch === 1 ? 0 : state.windSpeed7Gear
  if (state.turbo === 1) return 7
  return state.silenceSwitch === 1 ? 8 : state.windSpeed
}

export function airflowOptions(unit: Unit, axis: 'vertical' | 'horizontal'): [number, string][] {
  const value = unit.state[axis + 'Direction']
  if (value === undefined || ![1, 2, 3, 4, 8, 9, 10, 11, 12, 13].includes(value)) return []
  const positions = axis === 'vertical' ? ['Top', 'Upper', 'Middle', 'Lower', 'Bottom'] : ['Left', 'Center-left', 'Center', 'Center-right', 'Right']
  return [[1, 'Swing'], [8, 'Stop swing'], ...positions.map((label, index): [number, string] => [index + 9, label])]
}

export function desiredState(unit: Unit, { key, value }: Command): Record<string, number> {
  const state = unit.state
  const desired: Record<string, number> = {}
  const reset = (...keys: string[]) => keys.forEach((name) => { if (state[name] !== undefined) desired[name] = 0 })
  if (!unit.online || !unit.supported) throw new Error('This AC is offline or its controls are unavailable.')
  if (key === 'powerSwitch' && [0, 1].includes(value)) return { powerSwitch: value }
  if (state.powerSwitch !== 1) throw new Error('Turn on the AC before changing its settings.')
  if (key === 'targetTemperature' && state[key] !== undefined && Number.isInteger(value) && value >= unit.min && value <= unit.max) return { targetTemperature: value }
  if (key === 'workMode' && state[key] !== undefined && modes[value]) {
    reset('ECO', 'turbo', 'sleep')
    return { ...desired, workMode: value }
  }
  if (key === 'fan' && state.workMode !== 2 && fanOptions(unit).some(([option]) => option === value)) {
    reset('ECO')
    if (sevenSpeed(unit)) return { ...desired, windSpeedAutoSwitch: Number(value === 0), windSpeed7Gear: value }
    reset('highTemperatureWind', 'turbo', 'silenceSwitch')
    if (value === 7) desired.turbo = 1
    if (value === 8) desired.silenceSwitch = 1
    return { ...desired, windSpeed: value === 7 ? 6 : value === 8 ? 2 : value }
  }
  if (Object.hasOwn(features, key) && [0, 1].includes(state[key] ?? -1) && [0, 1].includes(value)) {
    if (key !== 'ECO' || value === 0 || state.workMode === 1) {
      if (key === 'ECO' && value === 1) reset('turbo')
      return { ...desired, [key]: value }
    }
  }
  for (const axis of ['vertical', 'horizontal'] as const) {
    if (key === axis + 'Direction' && airflowOptions(unit, axis).some(([option]) => option === value)) {
      if (state[axis + 'Switch'] !== undefined) desired[axis + 'Switch'] = Number(value === 1)
      return { ...desired, [key]: value }
    }
  }
  if (key === 'sleep' && sleepOptions.some(([option]) => option === state.sleep) && sleepOptions.some(([option]) => option === value) && (value === 0 || state.workMode === 1 || state.workMode === 4)) return { sleep: value }
  throw new Error('This setting is unavailable for the AC’s current state.')
}

export function energyWindow(timeZone: string, now = new Date()): EnergyDay[] {
  const dateFormat = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' })
  const weekday = new Intl.DateTimeFormat('en', { timeZone: 'UTC', weekday: 'short' })
  const parts = Object.fromEntries(dateFormat.formatToParts(now).map(({ type, value }) => [type, value]))
  return Array.from({ length: 7 }, (_, index) => {
    const date = new Date(Date.UTC(Number(parts.year), Number(parts.month) - 1, Number(parts.day) + index - 6))
    return { date: date.toISOString().slice(0, 10), label: weekday.format(date), kWh: null }
  })
}
