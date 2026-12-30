import { QueryClientProvider } from '@tanstack/react-query'
import { createQueryClient } from './queryClient'
import { createBrowserRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { createRoutes } from './routes'

const queryClient = createQueryClient()
const router = createBrowserRouter(createRoutes(queryClient))

export default function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  )
}
