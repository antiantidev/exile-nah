import React, { useEffect, useMemo, useState } from 'react';
import { invoke } from '@tauri-apps/api/core';
import { ArrowLeft, ChevronRight, File, Folder, FolderSearch, LoaderCircle, Search } from 'lucide-react';
import { translate, translateError } from './i18n';

const formatSize = size => size < 1024 ? `${size} B` : size < 1024 * 1024 ? `${(size / 1024).toFixed(1)} KB` : `${(size / (1024 * 1024)).toFixed(1)} MB`;
const PAGE_SIZE = 200;

function TexturePreview({ texture, name }) {
  const canvas = React.useRef(null);
  useEffect(() => {
    const raw = atob(texture.rgba);
    const pixels = new Uint8ClampedArray(raw.length);
    for (let i = 0; i < raw.length; i++) pixels[i] = raw.charCodeAt(i);
    canvas.current.getContext('2d').putImageData(new ImageData(pixels, texture.width, texture.height), 0, 0);
  }, [texture]);
  return <div className="preview-image"><canvas ref={canvas} width={texture.width} height={texture.height} aria-label={name}/></div>;
}

export default function GameExplorer({ game, gamePath, language, onChooseGameFile, onBusyChange }) {
  const t = value => translate(language, value);
  const [folder, setFolder] = useState('');
  const [entries, setEntries] = useState([]);
  const [preview, setPreview] = useState(null);
  const [selected, setSelected] = useState('');
  const [query, setQuery] = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [page, setPage] = useState(0);
  const [request, setRequest] = useState({ action: 'explorer-list', gameDataPath: '', id: 0 });
  useEffect(() => {
    if (!gamePath.trim()) return;
    let cancelled = false;
    setLoading(true); onBusyChange(true); setError('');
    invoke('execute', { request: { action: request.action, game, path: gamePath, gameDataPath: request.gameDataPath } }).then(result => {
      if (cancelled) return;
      if (request.action === 'explorer-list') { setFolder(result.path); setEntries(result.entries); setQuery(''); setPage(0); }
      else setPreview(result);
    }).catch(e => { if (!cancelled) setError(String(e)); }).finally(() => { if (!cancelled) setLoading(false); onBusyChange(false); });
    return () => { cancelled = true; };
  }, [game, gamePath, request, onBusyChange]);
  const filtered = useMemo(() => entries.filter(entry => entry.name.toLowerCase().includes(query.trim().toLowerCase())), [entries, query]);
  const visible = filtered.slice(page * PAGE_SIZE, (page + 1) * PAGE_SIZE);
  const openFolder = path => { setSelected(''); setPreview(null); setRequest(old => ({ action:'explorer-list', gameDataPath:path, id:old.id+1 })); };
  const openFile = name => { const path = folder ? `${folder}/${name}` : name; setSelected(path); setPreview(null); setRequest(old => ({ action:'explorer-read', gameDataPath:path, id:old.id+1 })); };
  const parent = folder.includes('/') ? folder.slice(0, folder.lastIndexOf('/')) : '';
  return <section className="explorer">
    {!gamePath.trim() ? <div className="explorer-empty"><FolderSearch size={24}/><strong>{t('Choose your game file first')}</strong><p>{t('Select your game data file to browse its contents.')}</p><button className="secondary" onClick={onChooseGameFile}>{t('Go to game file')}</button></div> : <>
      <div className="explorer-layout"><div className="explorer-files"><div className="explorer-sidebar-heading"><span>{t('Files')}</span><span>{game === 'PoE1' ? 'POE 1' : 'POE 2'}</span></div><button className="explorer-root" disabled={loading} onClick={() => openFolder('')}><Folder size={15}/><strong>Content</strong><span>{t('Game data')}</span></button><div className="explorer-search search-wrap"><Search size={15}/><input className="search" aria-label={t('Filter current folder')} placeholder={t('Filter current folder')} value={query} onChange={e => { setQuery(e.target.value); setPage(0); }}/></div><div className="explorer-list">{visible.map(entry => <button key={entry.kind+entry.name} className={'explorer-item '+(selected === (folder ? `${folder}/${entry.name}` : entry.name) ? 'selected' : '')} disabled={loading} onClick={() => entry.kind === 'folder' ? openFolder(folder ? `${folder}/${entry.name}` : entry.name) : openFile(entry.name)}>{entry.kind === 'folder' ? <Folder size={16}/> : <File size={16}/>}<span>{entry.name}</span>{entry.kind === 'folder' ? <ChevronRight size={14}/> : <small>{formatSize(entry.size)}</small>}</button>)}{!loading && !error && !filtered.length && <p className="explorer-empty-list">{t('No files found in this folder.')}</p>}</div><div className="explorer-list-footer"><span>{filtered.length} {t('items')}</span><div className="explorer-pagination"><button disabled={page === 0 || loading} onClick={() => setPage(p => p - 1)} aria-label={t('Previous')}>‹</button><span>{filtered.length ? page + 1 : 0} / {Math.ceil(filtered.length / PAGE_SIZE)}</span><button disabled={(page + 1) * PAGE_SIZE >= filtered.length || loading} onClick={() => setPage(p => p + 1)} aria-label={t('Next')}>›</button></div></div></div>
      <div className="explorer-workspace"><div className="explorer-tabs"><div className="explorer-tab"><File size={14}/><span>{selected ? selected.split('/').pop() : t('Preview')}</span></div><span className="explorer-readonly">{t('Read only')}</span></div><div className="explorer-toolbar"><button className="explorer-back" disabled={loading || !folder} aria-label={t('Parent folder')} onClick={() => openFolder(parent)}><ArrowLeft size={16}/></button><div className="explorer-path" title={folder || '/'}><button disabled={loading} onClick={() => openFolder('')}>Content</button>{folder.split('/').filter(Boolean).map((part, i, all) => <React.Fragment key={i}><ChevronRight size={13}/><button disabled={loading} onClick={() => openFolder(all.slice(0,i+1).join('/'))}>{part}</button></React.Fragment>)}{selected && <><ChevronRight size={13}/><span>{selected.split('/').pop()}</span></>}</div></div><div className="explorer-preview">{loading ? <div className="explorer-empty"><LoaderCircle className="explorer-spinner" size={22}/><strong>{request.action === 'explorer-list' ? t('Reading the game index…') : t('Reading file…')}</strong><p>{t('Large game files may take a moment.')}</p></div> : error ? <div className="explorer-empty explorer-error"><strong>{t('Could not open game data')}</strong><p>{translateError(language,error)}</p><button className="secondary" onClick={() => setRequest(old => ({...old,id:old.id+1}))}>{t('Try again')}</button></div> : preview ? <><div className="preview-header"><div><strong title={preview.path}>{preview.path.split('/').pop()}</strong><small title={preview.path}>{preview.path}</small></div><span>{formatSize(preview.size)} · {preview.encoding}</span></div>{preview.previewNotice && <p className="preview-warning">{translateError(language, preview.previewNotice)}</p>}{preview.table && <div className="table-summary"><strong>{t('Table structure')}</strong><span>{t('Rows')}: {preview.table.rows}</span><span>{t('Row width')}: {preview.table.rowWidth} B</span><span>{t('Data offset')}: {preview.table.dataOffset}</span><small>{t('Column types require a matching schema.')}</small></div>}{preview.texture ? <TexturePreview texture={preview.texture} name={preview.path.split('/').pop()}/> : preview.image ? <div className="preview-image"><img src={preview.image} alt={preview.path.split('/').pop()}/></div> : preview.text !== null ? <pre className="preview-code">{preview.text}</pre> : <><p className="preview-warning">{preview.table ? t('First 20 rows, up to 64 bytes per row, shown as hex.') : t('Binary file: showing the first bytes in hexadecimal.')}</p><pre className="preview-code hex">{preview.table ? preview.table.rowsPreview.map(row => `${String(row.index).padStart(5, '0')}  ${row.hex.match(/.{1,2}/g)?.join(' ') ?? ''}`).join('\n') : preview.hex?.match(/.{1,32}/g)?.map(row => row.match(/.{1,2}/g).join(' ')).join('\n')}</pre></>}{preview.truncated && <div className="preview-limit">{t('Preview limited to the first 256 KB.')}</div>}</> : <div className="explorer-empty"><File size={22}/><strong>{t('Select a file')}</strong><p>{t('Choose a file on the left to preview its contents.')}</p></div>}</div></div></div>
    </>}
  </section>;
}
