import { z } from 'zod'
import { date, useAdminQuery } from './adminApi'
import { Data } from './Shared'
import { bytes } from '../library/format'
const resource = z.object({
  value: z.number(),
  limit: z.number().nullable(),
  status: z.enum(['normal', 'warning', 'critical']).nullable(),
})
const runtime = z.object({
  dotNet: z.string(),
  uptimeSeconds: z.number(),
  workingSetBytes: resource,
  managedHeapBytes: z.number(),
  cpuPercent: resource.nullable(),
  peakWorkingSetBytes: z.number(),
  containerMemoryBytes: resource.nullable(),
  containerPeakBytes: z.number().nullable(),
  throttledPeriodsPercent: z.number().nullable(),
  openLiveTransports: z.int(),
  imagesProcessing: z.int(),
  imagesWaiting: z.int(),
  liveCacheBytes: resource,
  cachedRooms: z.int(),
})
const report = z.object({
  generatedAt: z.string(),
  runtime,
  api: z.object({
    day: z.string(),
    requests: z.int(),
    clientErrors: z.int(),
    serverErrors: z.int(),
    averageMilliseconds: z.number(),
    maxMilliseconds: z.number(),
  }),
  database: z.object({
    bytes: resource,
    connections: z.int(),
    activeConnections: z.int(),
    serverConnections: resource,
  }),
  signalRConnections: z.int(),
  liveGames: resource,
  storage: z.object({
    provider: z.string(),
    bytes: resource,
    reads: resource,
    writes: resource,
  }),
  emailsToday: resource,
  lastCleanup: z
    .object({
      at: z.string(),
      mode: z.string(),
      processed: z.int(),
      deferred: z.boolean(),
      milliseconds: z.number(),
    })
    .nullable(),
})
const number = (n: number) =>
  n.toLocaleString('uk-UA', { maximumFractionDigits: 2 })
function Usage({
  label,
  value,
  format = number,
}: {
  label: string
  value: z.infer<typeof resource> | null
  format?: (n: number) => string
}) {
  return (
    <div>
      <dt>{label}</dt>
      <dd data-level={value?.status}>
        {value ? format(value.value) : '—'}
        {value?.limit ? ' / ' + format(value.limit) : ''}
        {value?.status === 'critical'
          ? ' · ≥90%'
          : value?.status === 'warning'
            ? ' · ≥80%'
            : ''}
      </dd>
    </div>
  )
}
export default function Monitoring() {
  const query = useAdminQuery('monitoring', report)
  return (
    <Data query={query}>
      {({
        runtime: r,
        api,
        database: db,
        storage,
        generatedAt,
        signalRConnections,
        liveGames,
        emailsToday,
        lastCleanup: c,
      }) => (
        <>
          <div className="adm-total">
            {date(generatedAt)}
            <button
              onClick={() => void query.refetch()}
              disabled={query.isFetching}
            >
              Оновити
            </button>
          </div>
          <h2>Сервер · .NET {r.dotNet}</h2>
          <dl>
            <div>
              <dt>Час роботи</dt>
              <dd>{number(r.uptimeSeconds / 60)} хв</dd>
            </div>
            <Usage label="CPU, %" value={r.cpuPercent} />
            <div>
              <dt>Періоди обмеження CPU</dt>
              <dd>
                {r.throttledPeriodsPercent === null
                  ? '—'
                  : number(r.throttledPeriodsPercent) + '%'}
              </dd>
            </div>
            <Usage
              label="Оперативна пам’ять"
              value={r.workingSetBytes}
              format={bytes}
            />
            <div>
              <dt>Пік пам’яті процесу</dt>
              <dd>{bytes(r.peakWorkingSetBytes)}</dd>
            </div>
            <div>
              <dt>Керована пам’ять</dt>
              <dd>{bytes(r.managedHeapBytes)}</dd>
            </div>
            <Usage
              label="Пам’ять контейнера"
              value={r.containerMemoryBytes}
              format={bytes}
            />
            {r.containerPeakBytes !== null && (
              <div>
                <dt>Пік контейнера</dt>
                <dd>{bytes(r.containerPeakBytes)}</dd>
              </div>
            )}
          </dl>
          <h2>API · {api.day} UTC</h2>
          <dl>
            <div>
              <dt>Запити</dt>
              <dd>{api.requests}</dd>
            </div>
            <div>
              <dt>Помилки клієнта / сервера</dt>
              <dd>
                {api.clientErrors} / {api.serverErrors}
              </dd>
            </div>
            <div>
              <dt>Середній / максимальний час, мс</dt>
              <dd>
                {number(api.averageMilliseconds)} /{' '}
                {number(api.maxMilliseconds)}
              </dd>
            </div>
            <Usage label="Листи за сьогодні" value={emailsToday} />
          </dl>
          <h2>Ігри наживо</h2>
          <dl>
            <Usage label="Активні кімнати" value={liveGames} />
            <div>
              <dt>SignalR / відкриті з’єднання</dt>
              <dd>
                {signalRConnections} / {r.openLiveTransports}
              </dd>
            </div>
            <Usage
              label={'Кеш кімнат (' + r.cachedRooms + ')'}
              value={r.liveCacheBytes}
              format={bytes}
            />
          </dl>
          <h2>PostgreSQL</h2>
          <dl>
            <Usage label="Обсяг бази" value={db.bytes} format={bytes} />
            <div>
              <dt>Активні / усі підключення бази</dt>
              <dd>
                {db.activeConnections} / {db.connections}
              </dd>
            </div>
            <Usage label="Підключення сервера" value={db.serverConnections} />
          </dl>
          <h2>Сховище · {storage.provider}</h2>
          <dl>
            <Usage label="Обсяг" value={storage.bytes} format={bytes} />
            <Usage label="Читання" value={storage.reads} />
            <Usage label="Записи" value={storage.writes} />
            <div>
              <dt>Зображення в обробці / у черзі</dt>
              <dd>
                {r.imagesProcessing} / {r.imagesWaiting}
              </dd>
            </div>
          </dl>
          <h2>Останнє очищення</h2>
          <p>
            {c
              ? date(c.at) +
                ' · ' +
                c.mode +
                ' · оброблено ' +
                c.processed +
                ' за ' +
                c.milliseconds +
                ' мс' +
                (c.deferred ? ' · частину відкладено' : '')
              : 'Ще немає даних.'}
          </p>
        </>
      )}
    </Data>
  )
}
