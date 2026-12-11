import React, { useEffect, useState } from 'react';
import { getVersion } from '@tauri-apps/api/app';
import { check } from '@tauri-apps/plugin-updater';
import { relaunch } from '@tauri-apps/plugin-process';
import { LoaderCircle, RefreshCw } from 'lucide-react';
import { translate } from './i18n';

export default function About({ language, busy, setBusy }) {
  const t = text => translate(language, text);
  const [version, setVersion] = useState('');
  const [state, setState] = useState('idle');
  const [update, setUpdate] = useState(null);
  const [progress, setProgress] = useState(null);
  useEffect(() => { getVersion().then(setVersion).catch(() => setVersion('?')); }, []);
  async function checkUpdate() {
    setState('checking'); setUpdate(null); setProgress(null);
    try { const next = await check({ timeout: 15000 }); setUpdate(next); setState(next ? 'available' : 'current'); }
    catch { setState('error'); }
  }
  async function install() {
    if (!update || busy) return;
    setBusy(true); setState('downloading');
    let downloaded = 0, total = 0;
    try {
      await update.downloadAndInstall(event => {
        if (event.event === 'Started') total = event.data.contentLength || 0;
        if (event.event === 'Progress') downloaded += event.data.chunkLength;
        setProgress(total ? Math.min(100, Math.round(downloaded / total * 100)) : null);
      });
      setState('restarting'); await relaunch();
    } catch { setState('install-error'); setBusy(false); }
  }
  const status = { idle:'Check for the latest version.', checking:'Checking for updates…', current:'You are using the latest version.', available:'A new version is available.', downloading:'Downloading and installing the update…', restarting:'Restarting the app…', error:'Could not check for updates. Check your connection or try again later.', 'install-error':'Could not install the update. Please try again.' };
  return <section className="detail about-card"><div className="detail-title"><div><h2>{t('About Exile Nah')}</h2><p>{t('Version and updates')}</p></div><span className="version-badge" aria-label={`${t('Version')} ${version || '…'}`}><span>{t('Version')}</span><strong>v{version || '…'}</strong></span></div><div className="controls"><div className="update-row"><div><strong>{t('Software update')}</strong><p role="status" aria-live="polite">{t(status[state])}{state === 'available' && update ? ` · v${update.version}` : ''}</p></div>{state === 'available' ? <button className="primary" disabled={busy} onClick={install}>{t('Install update')}</button> : <button className="secondary" disabled={busy || state === 'checking' || state === 'restarting'} onClick={checkUpdate}>{state === 'checking' ? <LoaderCircle size={14}/> : <RefreshCw size={14}/>} {t('Check for updates')}</button>}</div>{state === 'downloading' && <progress className="update-progress" max="100" {...(progress === null ? {} : {value:progress})} aria-label={t('Downloading and installing the update…')}/>}<p className="update-note">{t('Updates are verified before installation. The app will restart to finish.')}</p></div></section>;
}
