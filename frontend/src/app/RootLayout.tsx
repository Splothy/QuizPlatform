import { Link, Outlet, useMatch } from 'react-router'
import { useLocalStorage } from '../shared/hooks/useLocalStorage'
import SearchBar from './SearchBar'
import Icon from '../shared/components/Icon'

export type SearchContext = {
  search: string
  setSearch: (value: string) => void
}

export default function RootLayout() {
  const isCatalog = useMatch('/')
  const [search, setSearch] = useLocalStorage('quizzes.search')

  return (
    <>
      <header className="site-header">
        <div className="container header-content">
          <Link className="brand" to="/">
            <img src="/logo.svg" alt="" width="40" height="40" />
            QuizPlatform
          </Link>
          {isCatalog && (
            <>
              <SearchBar value={search} onChange={setSearch} />
              <Link className="button primary create-link" to="/quizzes/new">
                <Icon name="plus" /> Створити квіз
              </Link>
            </>
          )}
        </div>
      </header>
      <main className="container">
        <Outlet context={{ search, setSearch } satisfies SearchContext} />
      </main>
    </>
  )
}
