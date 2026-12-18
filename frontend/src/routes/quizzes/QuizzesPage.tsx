import { useQuery } from '@tanstack/react-query'
import { useOutletContext } from 'react-router'
import type { SearchContext } from '../../app/RootLayout'
import { categoriesQuery, quizzesQuery } from '../../shared/api/quizzesApi'
import RequestError from '../../shared/components/RequestError'
import { useLocalStorage } from '../../shared/hooks/useLocalStorage'
import CategoryFilter from './components/CategoryFilter'
import QuizList from './components/QuizList'

export default function QuizzesPage() {
  const { search, setSearch } = useOutletContext<SearchContext>()
  const [savedCategory, setCategoryId] = useLocalStorage('quizzes.category')
  const quizzesRequest = useQuery(quizzesQuery)
  const categoriesRequest = useQuery(categoriesQuery)

  if (quizzesRequest.isError || categoriesRequest.isError) {
    function retry() {
      if (quizzesRequest.isError) void quizzesRequest.refetch()
      if (categoriesRequest.isError) void categoriesRequest.refetch()
    }
    return (
      <RequestError
        error={quizzesRequest.error ?? categoriesRequest.error}
        onRetry={retry}
      />
    )
  }

  if (quizzesRequest.isPending || categoriesRequest.isPending)
    return (
      <p className="empty" role="status">
        <title>Каталог квізів · QuizPlatform</title>
        Завантаження каталогу…
      </p>
    )

  const quizzes = quizzesRequest.data
  const categories = categoriesRequest.data
  const categoryId = categories.some(
    (category) => category.id === savedCategory,
  )
    ? savedCategory
    : ''
  const query = search.trim().toLocaleLowerCase('uk')
  const filteredQuizzes = quizzes.filter(
    (quiz) =>
      quiz.title.toLocaleLowerCase('uk').includes(query) &&
      (!categoryId ||
        quiz.categories.some((category) => category.id === categoryId)),
  )

  function resetFilters() {
    setSearch('')
    setCategoryId('')
  }

  return (
    <>
      <title>Каталог квізів · QuizPlatform</title>
      <div className="catalog-heading">
        <h1>
          Каталог квізів
          <svg
            aria-hidden="true"
            viewBox="0 0 38 36"
            fill="none"
            stroke="currentColor"
            strokeWidth="5"
            strokeLinecap="round"
          >
            <path d="M4 15 8 3M14 21 28 8M20 31l15-3" />
          </svg>
        </h1>
        <span className="count" role="status">
          Знайдено: <strong>{filteredQuizzes.length}</strong>
        </span>
      </div>
      <CategoryFilter
        categories={categories}
        value={categoryId}
        onChange={setCategoryId}
      />
      {filteredQuizzes.length > 0 ? (
        <QuizList quizzes={filteredQuizzes} />
      ) : (
        <section className="empty">
          <h2>
            {quizzes.length
              ? 'Квізів не знайдено'
              : 'У каталозі ще немає квізів'}
          </h2>
          {quizzes.length > 0 && (
            <button type="button" onClick={resetFilters}>
              Скинути фільтри
            </button>
          )}
        </section>
      )}
    </>
  )
}
