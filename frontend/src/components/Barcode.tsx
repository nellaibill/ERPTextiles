import { useEffect, useRef } from 'react'
import JsBarcode from 'jsbarcode'

/** Code 128 barcode as SVG. Prints crisply on thermal label printers. */
export function Barcode({ value, height = 36, width = 1.4, fontSize = 11, displayValue = true }: {
  value: string; height?: number; width?: number; fontSize?: number; displayValue?: boolean
}) {
  const ref = useRef<SVGSVGElement>(null)
  useEffect(() => {
    if (ref.current && value) {
      try {
        JsBarcode(ref.current, value, { format: 'CODE128', height, width, fontSize, margin: 0, displayValue })
      } catch {
        /* invalid characters: leave blank */
      }
    }
  }, [value, height, width, fontSize, displayValue])
  return <svg ref={ref} />
}
