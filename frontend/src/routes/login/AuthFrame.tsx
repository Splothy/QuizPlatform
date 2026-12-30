import type { ReactNode } from 'react'
import { pageTitle } from '../../shared/brand'
import './auth.css'

export default function AuthFrame({
  title,
  children,
}: {
  title: string
  children: ReactNode
}) {
  return (
    <section className="auth" aria-labelledby="auth-title">
      <title>{pageTitle(title)}</title>
      <div className="auth-art" aria-hidden="true">
        <img src="/welcome.svg" width="500" height="430" alt="" />
      </div>
      <div className="auth-body">
        <h1 id="auth-title">{title}</h1>
        {children}
      </div>
    </section>
  )
}
