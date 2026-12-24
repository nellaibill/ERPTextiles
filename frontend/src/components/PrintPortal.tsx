import { useEffect, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'

/** Thermal rolls ("80mm auto", "58mm auto") print edge to edge; the receipt sets its own width. */
const isRoll = (page: string) => /^\d+mm\b/.test(page)

/**
 * Renders its children straight under <body>, hidden on screen. While it is mounted,
 * printing shows only this content (see .print-root in styles.css).
 */
export function PrintPortal({ children, page = 'A4' }: { children: ReactNode; page?: string }) {
  const [el] = useState(() => {
    const d = document.createElement('div')
    d.className = 'print-root'
    return d
  })
  useEffect(() => {
    document.body.appendChild(el)
    document.body.classList.add('printing')
    return () => {
      el.remove()
      document.body.classList.remove('printing')
    }
  }, [el])
  return createPortal(
    <>
      <style>{`@media print { @page { size: ${page}; margin: ${isRoll(page) ? '0' : '8mm'}; } }`}</style>
      {children}
    </>,
    el,
  )
}
