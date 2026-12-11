#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
use std::{io::{BufRead, BufReader, Read, Write}, process::{Child, ChildStdin, ChildStdout, Command, Stdio}, sync::Mutex};
use tauri::{Emitter, Manager};

struct ExplorerWorker { child: Child, stdin: ChildStdin, stdout: BufReader<ChildStdout> }
impl Drop for ExplorerWorker {
    fn drop(&mut self) { let _ = self.child.kill(); let _ = self.child.wait(); }
}
struct Job(Mutex<Option<ExplorerWorker>>);
struct ExplorerContext(Mutex<Option<serde_json::Value>>);

fn sidecar_path(app: &tauri::AppHandle) -> Result<std::path::PathBuf, String> {
    if cfg!(debug_assertions) { Ok(std::path::PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("binaries/sidecar/ExileNah.Sidecar.exe")) }
    else { Ok(app.path().resource_dir().map_err(|e| e.to_string())?.join("sidecar/ExileNah.Sidecar.exe")) }
}
fn command(app: &tauri::AppHandle) -> Result<Command, String> {
    let mut command = Command::new(sidecar_path(app)?);
    command.stdin(Stdio::piped()).stdout(Stdio::piped());
    #[cfg(windows)] { use std::os::windows::process::CommandExt; command.creation_flags(0x08000000); }
    Ok(command)
}
fn start_explorer(app: &tauri::AppHandle) -> Result<ExplorerWorker, String> {
    let mut child = command(app)?.arg("--explorer-server").stderr(Stdio::null()).spawn().map_err(|e| format!("Could not start the game data engine: {e}"))?;
    let stdin = child.stdin.take().ok_or("Could not open engine input")?;
    let stdout = BufReader::new(child.stdout.take().ok_or("Could not open engine output")?);
    Ok(ExplorerWorker { child, stdin, stdout })
}
fn result(response: serde_json::Value) -> Result<serde_json::Value, String> {
    if response["ok"] == true { Ok(response["data"].clone()) } else { Err(response["error"].as_str().unwrap_or("Engine failed.").to_string()) }
}

#[tauri::command]
async fn execute(app: tauri::AppHandle, request: serde_json::Value) -> Result<serde_json::Value, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<Job>();
        let mut worker = state.0.try_lock().map_err(|_| "Another operation is running.".to_string())?;
        let action = request["action"].as_str().unwrap_or("");
        if action == "explorer-list" || action == "explorer-read" {
            if worker.is_none() { *worker = Some(start_explorer(&app)?); }
            let io_result = (|| -> Result<serde_json::Value, String> {
                let server = worker.as_mut().ok_or("Explorer is unavailable")?;
                writeln!(server.stdin, "{request}").map_err(|e| format!("Explorer stopped: {e}"))?;
                server.stdin.flush().map_err(|e| format!("Explorer stopped: {e}"))?;
                let mut line = String::new();
                if server.stdout.read_line(&mut line).map_err(|e| format!("Explorer stopped: {e}"))? == 0 { return Err("Explorer stopped unexpectedly.".into()); }
                serde_json::from_str(&line).map_err(|e| format!("Invalid explorer response: {e}"))
            })();
            return match io_result { Ok(response) => result(response), Err(error) => { worker.take(); Err(error) } };
        }
        // Release open game data and memory before another operation can access it.
        worker.take();
        let mut child = command(&app)?.stderr(Stdio::piped()).spawn().map_err(|e| format!("Could not start the game data engine: {e}"))?;
        child.stdin.take().ok_or("Could not open engine input")?.write_all(request.to_string().as_bytes()).map_err(|e| e.to_string())?;
        let stdout = child.stdout.take().ok_or("Could not open engine output")?;
        let mut response = None;
        for line in BufReader::new(stdout).lines() {
            let line = line.map_err(|e| e.to_string())?;
            let message: serde_json::Value = serde_json::from_str(&line).map_err(|e| format!("Invalid engine response: {e}"))?;
            if let Some(progress) = message.get("progress") { let _ = app.emit("patch-progress", progress); } else { response = Some(message); }
        }
        let mut stderr = String::new();
        if let Some(mut pipe) = child.stderr.take() { let _ = pipe.read_to_string(&mut stderr); }
        child.wait().map_err(|e| e.to_string())?;
        result(response.ok_or_else(|| format!("Engine failed: {stderr}"))?)
    }).await.map_err(|e| e.to_string())?
}

#[tauri::command]
async fn explorer_close(app: tauri::AppHandle) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state = app.state::<Job>();
        let mut worker = state.0.lock().map_err(|e| e.to_string())?;
        worker.take();
        Ok(())
    }).await.map_err(|e| e.to_string())?
}

#[tauri::command]
async fn open_explorer(app: tauri::AppHandle, game: String, path: String, language: String) -> Result<(), String> {
    tauri::async_runtime::spawn_blocking(move || {
        if let Some(window) = app.get_webview_window("explorer") {
            let state = app.state::<ExplorerContext>();
            let saved = state.0.lock().map_err(|e| e.to_string())?;
            if saved.as_ref().is_some_and(|context| context["game"].as_str() != Some(game.as_str()) || context["path"].as_str() != Some(path.as_str())) {
                return Err("Game Explorer is already open for a different game file. Close it first.".into());
            }
            drop(saved);
            window.unminimize().map_err(|e| e.to_string())?;
            window.set_focus().map_err(|e| e.to_string())?;
            return Ok(());
        }
        if path.trim().is_empty() { return Err("Choose your game data file first.".into()); }
        if game != "PoE1" && game != "PoE2" { return Err("Unknown game.".into()); }
        let context = app.state::<ExplorerContext>();
        *context.0.lock().map_err(|e| e.to_string())? = Some(serde_json::json!({ "game": game, "path": path, "language": language }));
        tauri::WebviewWindowBuilder::new(&app, "explorer", tauri::WebviewUrl::App("index.html".into()))
            .title("Exile Nah — Game Explorer").inner_size(1100.0, 760.0).min_inner_size(800.0, 560.0).decorations(false)
            .build().map_err(|e| e.to_string())?;
        Ok(())
    }).await.map_err(|e| e.to_string())?
}

#[tauri::command]
fn explorer_context(window: tauri::WebviewWindow, app: tauri::AppHandle) -> Result<serde_json::Value, String> {
    if window.label() != "explorer" { return Err("Explorer context unavailable.".into()); }
    app.state::<ExplorerContext>().0.lock().map_err(|e| e.to_string())?.clone().ok_or_else(|| "Explorer context unavailable.".into())
}

fn main() {
    tauri::Builder::default()
        .manage(Job(Mutex::new(None))).manage(ExplorerContext(Mutex::new(None)))
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_updater::Builder::new().build())
        .plugin(tauri_plugin_process::init())
        .on_window_event(|window, event| {
            if window.label() == "explorer" && matches!(event, tauri::WindowEvent::Destroyed) {
                let app = window.app_handle().clone();
                tauri::async_runtime::spawn_blocking(move || {
                    if let Ok(mut worker) = app.state::<Job>().0.lock() { worker.take(); }
                });
            }
        })
        .invoke_handler(tauri::generate_handler![execute, explorer_close, open_explorer, explorer_context])
        .run(tauri::generate_context!()).expect("error running Exile Nah");
}
