import { hash, seeded } from './format'

export interface ReceiptLine {
  label: string
  value: string
}

export interface ReceiptProps {
  title: string
  subtitle: string
  lines: ReceiptLine[]
  total: string
  footer: string[]
  /** Seeds the (purely decorative) barcode, so one receipt always prints the same one. */
  code: string
}

// "Paragon niefiskalny": the year itemised like a shop receipt, cashier Wojtuś. Numbers only,
// no quotes and nobody else's name, so a screenshot of it is safe to post anywhere.
export function Receipt({ title, subtitle, lines, total, footer, code }: ReceiptProps) {
  const random = seeded(hash(code))
  const bars = Array.from({ length: 46 }, () => 1 + Math.floor(random() * 3))

  return (
    <div className="wr-receipt">
      <h3>{title}</h3>
      <small>{subtitle}</small>
      <hr />
      {lines.map((line) => (
        <div key={line.label} className="wr-receipt-line">
          <span>{line.label}</span>
          <i />
          <b>{line.value}</b>
        </div>
      ))}
      <hr />
      <div className="wr-receipt-total">
        <span>SUMA</span>
        <span>{total}</span>
      </div>
      <hr />
      {footer.map((line) => (
        <small key={line} style={{ display: 'block', textAlign: 'center', fontSize: '0.92em' }}>
          {line}
        </small>
      ))}
      <div className="wr-barcode" aria-hidden="true">
        {bars.map((width, i) => (
          <i key={i} style={{ width: `${width * 0.12}em`, opacity: i % 2 === 0 ? 1 : 0 }} />
        ))}
      </div>
    </div>
  )
}
