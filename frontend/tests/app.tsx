import { StrictMode } from 'react'
import { render } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'
import { createMemoryRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { createQueryClient } from '../src/app/queryClient'
import { createRoutes } from '../src/app/routes'

export function renderApp(url = '/') {
  const client = createQueryClient()
  const router = createMemoryRouter(createRoutes(client), {
    initialEntries: [url],
  })
  render(
    <StrictMode>
      <QueryClientProvider client={client}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </StrictMode>,
  )
  return { client, router }
}
