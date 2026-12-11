import React, { useEffect, useState } from 'react';
import { invoke } from '@tauri-apps/api/core';
import { getCurrentWindow } from '@tauri-apps/api/window';
import { LoaderCircle, Minus, Square, X } from 'lucide-react';
import GameExplorer from './GameExplorer';
import { translate } from './i18n';

export default function ExplorerWindow() {
  const [context, setContext] = useState(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { invoke('explorer_context').then(setContext).catch(e => setError(String(e))); }, []);
  const language = context?.language === 'vi' ? 'vi' : 'en';
  const t = text => translate(language, text);
  const windowAction = action => getCurrentWindow()[action]().catch(e => setError(String(e)));
  return <div className="app-shell explorer-window">
    <div className="titlebar" data-tauri-drag-region><div className="titlebar-name" data-tauri-drag-region><span className="brand-symbol" data-tauri-drag-region>▲</span><span data-tauri-drag-region>Exile Nah</span><span className="titlebar-divider" data-tauri-drag-region/><span className="titlebar-subtitle" data-tauri-drag-region>{t('Game Explorer')}</span></div><div className="window-controls"><button aria-label={t('Minimize window')} title={t('Minimize')} onClick={() => windowAction('minimize')}><Minus size={15}/></button><button aria-label={t('Maximize or restore window')} title={t('Maximize or restore')} onClick={() => windowAction('toggleMaximize')}><Square size={12}/></button><button className="window-close" aria-label={t('Close window')} title={t('Close')} onClick={() => windowAction('close')}><X size={15}/></button></div></div>
    <main className="explorer-window-main">{error ? <div className="notice error" role="alert">{error}</div> : context ? <GameExplorer game={context.game} gamePath={context.path} language={language} onChooseGameFile={() => windowAction('close')} onBusyChange={setBusy}/> : <div className="explorer-empty"><LoaderCircle className="explorer-spinner" size={22}/></div>}<footer className="explorer-window-footer"><span className="explorer-status"><span className={'explorer-status-dot' + (busy ? ' busy' : '')}/>{busy ? t('If you close now, the game file is released when the current read finishes.') : t('Game data is released when this window closes.')}</span>{context && <span>{context.game === 'PoE1' ? 'PoE 1' : 'PoE 2'} <span className="status-divider">/</span> {t('Read only')}</span>}</footer></main>
  </div>;
}
