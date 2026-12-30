import { useRef } from 'react'
import { pageTitle } from '../../shared/brand'
import RequestError from '../../shared/components/RequestError'
import Pagination from '../../shared/components/Pagination'
import Icon from '../../shared/components/Icon'
import SearchBar from '../../app/SearchBar'
import CategoryFilter from './components/CategoryFilter'
import Hero from './components/Hero'
import QuizList from './components/QuizList'
import { useCatalog } from './useCatalog'
import './catalog.css'

export default function QuizzesPage() {
  const catalog = useRef<HTMLElement>(null)
  const {
    search,
    categories,
    quizzes,
    filters,
    filtered,
    reset,
    apply,
    goToPage,
    selected,
    saved,
    toggleSaved,
    emptyBookmarks,
    accountId,
    session,
  } = useCatalog()
  const data = quizzes.data
  const { min, max, untimed } = filters
  const duration = untimed
    ? 'Без таймера'
    : min && max
      ? min + '–' + max + ' хв'
      : min
        ? 'Від ' + min + ' хв'
        : max
          ? 'До ' + max + ' хв'
          : ''
  function retry() {
    if (session.isError) void session.refetch()
    if (quizzes.isError) void quizzes.refetch()
    if (categories.isError) void categories.refetch()
  }
  return (
    <>
      <title>{pageTitle('Каталог квізів')}</title>
      <Hero />
      <section
        className="container catalog"
        id="catalog"
        ref={catalog}
        tabIndex={-1}
        aria-labelledby="catalog-title"
      >
        <div className="catalog-heading">
          <h2 id="catalog-title">Каталог квізів</h2>
          <div className="catalog-tools">
            <SearchBar {...search} />
            <CategoryFilter
              categories={categories.data ?? []}
              value={filters}
              onChange={apply}
            />
            <button
              className="icon-button saved-filter"
              type="button"
              onClick={toggleSaved}
              aria-label="Збережені квізи"
              title="Збережені квізи"
              aria-pressed={saved}
            >
              <Icon name="bookmark" />
            </button>
          </div>
        </div>
        <div className="catalog-summary">
          <span role="status">
            {saved ? 'Збережені' : 'Популярні за 7 днів'}
            {emptyBookmarks ? ' · 0' : data ? ' · ' + data.total : ''}
          </span>
          {selected.map((c) => (
            <button
              key={c.id}
              onClick={() =>
                apply({
                  ...filters,
                  ids: filters.ids.filter((id) => id !== c.id),
                })
              }
              aria-label={'Прибрати тему ' + c.name}
            >
              {c.name}
              <Icon name="close" />
            </button>
          ))}
          {duration && (
            <button
              onClick={() =>
                apply({ ...filters, min: null, max: null, untimed: false })
              }
              aria-label="Прибрати тривалість"
            >
              {duration}
              <Icon name="close" />
            </button>
          )}
          {filtered && (
            <button className="reset-filters" type="button" onClick={reset}>
              Скинути фільтри
            </button>
          )}
        </div>
        {emptyBookmarks ? (
          <div className="empty">
            <h3>Ще немає закладок</h3>
            <button onClick={toggleSaved}>До всіх квізів</button>
          </div>
        ) : quizzes.isError || categories.isError || session.isError ? (
          <RequestError
            inline
            error={quizzes.error ?? categories.error ?? session.error}
            onRetry={retry}
          />
        ) : !data || !categories.data ? (
          <p className="empty" role="status">
            Завантаження каталогу…
          </p>
        ) : (
          <>
            {data.items.length ? (
              <QuizList
                quizzes={data.items}
                categories={categories.data}
                accountId={accountId}
              />
            ) : (
              <div className="empty">
                <h3>
                  {filtered
                    ? 'Квізів не знайдено'
                    : saved
                      ? 'Немає доступних закладок'
                      : 'У каталозі ще немає квізів'}
                </h3>
                {saved && <button onClick={toggleSaved}>До всіх квізів</button>}
              </div>
            )}
            <Pagination
              page={data.pageNumber}
              pages={Math.ceil(data.total / data.pageSize)}
              onChange={(page) => {
                goToPage(page)
                catalog.current?.focus({ preventScroll: true })
                catalog.current?.scrollIntoView?.()
              }}
            />
          </>
        )}
      </section>
    </>
  )
}
