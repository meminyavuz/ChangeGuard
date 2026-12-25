import { useState, type ReactNode } from 'react'
import { NavLink } from 'react-router'
import { Copyable } from './Copyable'
import { ErrorMessage } from './ErrorMessage'
import { Icon } from './Icon'

type Props<T> = {
  /** The SQL file, and the name that it gets on the computer of the user. */
  script: string
  scriptName: string
  output: string
  needs: string
  explanation: ReactNode
  /** Reads the chosen file, or throws an explanation. */
  read: (file: File) => Promise<T>
  children: (file: T) => ReactNode
}

/** Run a script on the own database, choose the file that it wrote, and then the children show what is in it. */
export function ScriptImport<T>({ script, scriptName, output, needs, explanation, read, children }: Props<T>) {
  const [file, setFile] = useState<{ content: T; number: number } | null>(null)
  const [error, setError] = useState<string | null>(null)

  async function choose(chosen: File | undefined) {
    if (!chosen) return
    setError(null)
    setFile(null)
    try {
      const content = await read(chosen)
      setFile({ content, number: Date.now() })
    } catch (reason) {
      setError((reason as Error).message)
    }
  }

  return (
    <>
      <nav className="tabs" aria-label="Ne alınacak">
        <NavLink to="/catalog/import" end>Tablolar ve kolonlar</NavLink>
        <NavLink to="/catalog/import/queries">Servislerin sorguları</NavLink>
      </nav>
      {!file && (
        <section className="panel" aria-label="Betiği çalıştır">
          <h2><span className="step">1</span> Betiği kendi veritabanında çalıştır</h2>
          {explanation}
          <p>
            <a className="button" download={scriptName} href={`data:text/plain;charset=utf-8,${encodeURIComponent(script)}`}>
              <Icon name="file" /> Betiği indir
            </a>
          </p>
          <Copyable name={`İndirdiğin klasörde çalıştır (${needs})`}
            value={`psql -XAtq -h SUNUCU -U KULLANICI -d VERITABANI -f ${scriptName} -o ${output}`} />
          <details>
            <summary>Betiğin içinde ne var?</summary>
            <pre className="script">{script}</pre>
          </details>
        </section>
      )}
      <section className="panel" aria-label="Dosyayı seç">
        <h2>{!file && <span className="step">2</span>} {file ? 'Başka bir dosya seç' : 'Çıkan dosyayı seç'}</h2>
        <label className={file ? 'drop small' : 'drop'}>
          <Icon name="file" />
          <span><strong>{output}</strong> dosyasını buraya bırak veya seçmek için tıkla</span>
          <input type="file" accept=".json,application/json" aria-label="Dosya" onChange={(event) => {
            choose(event.target.files?.[0])
            // The same file can be chosen again after it was changed.
            event.target.value = ''
          }} />
        </label>
        {error && <ErrorMessage message={error} />}
      </section>
      {file && <div key={file.number}>{children(file.content)}</div>}
    </>
  )
}
