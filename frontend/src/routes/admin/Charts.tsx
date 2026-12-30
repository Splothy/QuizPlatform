import { useMemo, useState, type MouseEvent } from 'react'
import './charts.css'

type Point = { label: string; value: number }
const metrics = [
  ['started', 'Розпочаті спроби'],
  ['completed', 'Завершені спроби'],
  ['registrations', 'Реєстрації'],
  ['activeUsers', 'Активні користувачі'],
  ['createdQuizzes', 'Створені квізи'],
  ['liveGames', 'Ігри наживо'],
] as const
const dayLabel = new Intl.DateTimeFormat('uk-UA', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
})
const number = new Intl.NumberFormat('uk-UA')
function plot(points: Point[], bars: boolean) {
  const maximum = Math.max(0, ...points.map((p) => p.value))
  const step = 10 ** Math.floor(Math.log10(Math.max(1, maximum / 4)))
  const top = Math.max(1, Math.ceil(maximum / (4 * step))) * 4 * step
  const width = 1000 / Math.max(1, points.length)
  const samples = points.map((p, i) => ({
    x: bars
      ? (i + 0.5) * width
      : points.length === 1
        ? 500
        : (1000 * i) / (points.length - 1),
    y: 180 * (1 - p.value / top),
  }))
  return {
    maximum,
    top,
    samples,
    width,
    line: samples.map((p) => p.x + ',' + p.y).join(' '),
  }
}
function Plot({
  points,
  title,
  bars = false,
}: {
  points: Point[]
  title: string
  bars?: boolean
}) {
  const [cursor, setCursor] = useState<number>()
  const { maximum, top, samples, width, line } = useMemo(
    () => plot(points, bars),
    [points, bars],
  )
  if (!maximum)
    return (
      <p className="chart-empty">{title} · за цей період немає активності.</p>
    )
  const last = points.length - 1
  const current = Math.min(
    cursor ?? (bars ? points.findIndex((p) => p.value === maximum) : last),
    last,
  )
  const selected = points[current]
  const marker = samples[current]
  if (!selected || !marker) return null
  function select(e: MouseEvent<HTMLDivElement>) {
    const rect = e.currentTarget.getBoundingClientRect()
    const ratio = (e.clientX - rect.left) / rect.width
    setCursor(
      Math.min(
        last,
        Math.max(
          0,
          bars ? Math.floor(ratio * points.length) : Math.round(ratio * last),
        ),
      ),
    )
  }
  const text = selected.label + ' · ' + number.format(selected.value)
  return (
    <div className="chart-plot">
      <div className="chart-current">
        <span>{selected.label}</span>
        <strong>{number.format(selected.value)}</strong>
      </div>
      <div className="chart-grid" aria-hidden="true">
        <div className="chart-axis">
          {[4, 3, 2, 1, 0].map((n) => (
            <span key={n}>{number.format((top * n) / 4)}</span>
          ))}
        </div>
        <div
          className="chart-surface"
          onPointerMove={(e) => {
            if (e.pointerType === 'mouse') select(e)
          }}
          onClick={select}
        >
          <svg viewBox="0 0 1000 180" preserveAspectRatio="none">
            {[0, 45, 90, 135, 180].map((y) => (
              <line
                key={y}
                x1="0"
                y1={y}
                x2="1000"
                y2={y}
                stroke="var(--line)"
                vectorEffect="non-scaling-stroke"
              />
            ))}
            {bars ? (
              samples.map(({ x, y }, i) => (
                <rect
                  key={x}
                  x={x - width * 0.39}
                  width={width * 0.78}
                  y={y}
                  height={180 - y}
                  fill={current === i ? 'var(--yellow)' : 'var(--sky)'}
                  stroke="var(--ink)"
                  vectorEffect="non-scaling-stroke"
                />
              ))
            ) : (
              <>
                {last > 0 && (
                  <polygon
                    points={'0,180 ' + line + ' 1000,180'}
                    fill="var(--sky)"
                    opacity=".45"
                  />
                )}
                <polyline
                  points={line}
                  fill="none"
                  stroke="var(--ink)"
                  strokeWidth="3"
                  vectorEffect="non-scaling-stroke"
                  strokeLinejoin="round"
                />
              </>
            )}
            <line
              x1={marker.x}
              y1={marker.y}
              x2={marker.x}
              y2="180"
              stroke="var(--ink)"
              strokeDasharray="4 4"
              vectorEffect="non-scaling-stroke"
            />
          </svg>
          <i style={{ left: marker.x / 10 + '%', top: marker.y / 1.8 + '%' }} />
        </div>
        <div className="chart-labels">
          <span>{points[0]?.label}</span>
          {last > 0 && <span>{points[last]?.label}</span>}
        </div>
      </div>
      {last > 0 && (
        <input
          type="range"
          aria-label={title}
          min={0}
          max={last}
          value={current}
          aria-valuetext={text}
          onChange={(e) => setCursor(e.target.valueAsNumber)}
        />
      )}
    </div>
  )
}

type Day = { day: string; metrics: Record<string, number | null> }
export function ActivityChart({ daily }: { daily: Day[] }) {
  const [key, setKey] = useState('started')
  const title = metrics.find(([id]) => id === key)?.[1] ?? 'Активність'
  const series = [...daily]
    .sort((a, b) => a.day.localeCompare(b.day))
    .map((d) => ({
      label: dayLabel.format(new Date(d.day)),
      value: d.metrics[key] ?? 0,
    }))
  return (
    <section className="chart" aria-label="Активність за днями">
      <div className="adm-tools">
        <h2>За днями</h2>
        <select
          aria-label="Показник графіка"
          value={key}
          onChange={(e) => setKey(e.target.value)}
        >
          {metrics.map(([id, label]) => (
            <option key={id} value={id}>
              {label}
            </option>
          ))}
        </select>
      </div>
      <Plot points={series} title={title} />
    </section>
  )
}
export function HourChart({
  hours,
}: {
  hours: { hour: number; games: number }[]
}) {
  const values = new Map(hours.map((row) => [row.hour, row.games]))
  const points = Array.from({ length: 24 }, (_, hour) => ({
    label: String(hour).padStart(2, '0') + ':00',
    value: values.get(hour) ?? 0,
  }))
  return (
    <section className="chart" aria-label="Розподіл ігор за годинами">
      <h2>Ігри за годинами UTC</h2>
      <Plot points={points} bars title="Початок ігор за годинами UTC" />
      <details>
        <summary>Кількість ігор за годинами</summary>
        <dl>
          {points.map((p) => (
            <div key={p.label}>
              <dt>{p.label}</dt>
              <dd>{number.format(p.value)}</dd>
            </div>
          ))}
        </dl>
      </details>
    </section>
  )
}
