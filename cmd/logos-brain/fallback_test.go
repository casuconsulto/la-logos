package main

import (
	"net"
	"net/http"
	"os"
	"path/filepath"
	"testing"
)

func TestResolveExplicitWins(t *testing.T) {
	m, p, src := resolveModelPython("/models/x", "/venv/python")
	if m != "/models/x" || p != "/venv/python" || src != "" {
		t.Fatalf("got %q %q %q", m, p, src)
	}
}

func TestResolveLegacySettings(t *testing.T) {
	cfg := t.TempDir()
	t.Setenv("XDG_CONFIG_HOME", cfg)
	t.Setenv("AppData", cfg) // windows UserConfigDir
	dir := filepath.Join(cfg, "la-logos")
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	err := os.WriteFile(filepath.Join(dir, "settings.json"),
		[]byte(`{"ModelDir":"C:\\models\\parakeet","Python":"C:\\venv\\python.exe"}`), 0o644)
	if err != nil {
		t.Fatal(err)
	}
	m, p, src := resolveModelPython("", "python")
	if m != `C:\models\parakeet` || p != `C:\venv\python.exe` || src == "" {
		t.Fatalf("got %q %q %q", m, p, src)
	}
}

func TestProbeExistingBrain(t *testing.T) {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	go http.Serve(ln, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Write([]byte(`{"state":"idle","asr_ready":true,"asr":"ready"}`))
	}))
	healthy, detail := probeExistingBrain(ln.Addr().String())
	if !healthy {
		t.Fatalf("want healthy, got %s", detail)
	}
}

func TestProbeNonBrain(t *testing.T) {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	go http.Serve(ln, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Write([]byte(`hello`))
	}))
	if healthy, _ := probeExistingBrain(ln.Addr().String()); healthy {
		t.Fatal("non-brain holder reported healthy")
	}
}

// oz jan 1: phoneme/streaming just load -- empty dirs
// discover the models under Documents/la-logos-models,
// required files and all; explicit dirs win.
func TestDiscoverAuxModelDirs(t *testing.T) {
	home := t.TempDir()
	t.Setenv("HOME", home)
	t.Setenv("USERPROFILE", home)
	base := filepath.Join(home, "Documents", "la-logos-models")
	zipa := filepath.Join(base, "zipa-small-crctc-500k")
	stream := filepath.Join(base, "streaming-zipformer-en-2023-06-26")
	for _, f := range []string{
		filepath.Join(zipa, "model.int8.onnx"),
		filepath.Join(zipa, "tokens.txt"),
		filepath.Join(stream, "encoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx"),
		filepath.Join(stream, "decoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx"),
		filepath.Join(stream, "joiner-epoch-99-avg-1-chunk-16-left-128.int8.onnx"),
		filepath.Join(stream, "tokens.txt"),
	} {
		if err := os.MkdirAll(filepath.Dir(f), 0o755); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(f, []byte("x"), 0o644); err != nil {
			t.Fatal(err)
		}
	}
	p, s := resolveAuxModelDirs("", "")
	if p != zipa || s != stream {
		t.Fatalf("discovered %q %q, want %q %q", p, s, zipa, stream)
	}
	p, s = resolveAuxModelDirs("/explicit/zipa", "/explicit/stream")
	if p != "/explicit/zipa" || s != "/explicit/stream" {
		t.Fatalf("explicit dirs overridden: %q %q", p, s)
	}
	// name match without required files does not count.
	if err := os.Remove(filepath.Join(zipa, "tokens.txt")); err != nil {
		t.Fatal(err)
	}
	if got := discoverAuxModelDir("zipa"); got != "" {
		t.Fatalf("incomplete zipa discovered: %q", got)
	}
}

// generic python resolves to the eval venv, never stays
// bare when the machine has one (oz jan 1).
func TestResolvePythonGenericFindsVenv(t *testing.T) {
	home := t.TempDir()
	t.Setenv("HOME", home)
	t.Setenv("USERPROFILE", home)
	cfg := t.TempDir()
	t.Setenv("XDG_CONFIG_HOME", cfg)
	t.Setenv("AppData", cfg)
	venv := filepath.Join(home, "Documents", "la-logos-eval",
		".venv", "Scripts", "python.exe")
	if err := os.MkdirAll(filepath.Dir(venv), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(venv, []byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	if got := resolvePython("python"); got != venv {
		t.Fatalf("resolvePython(python) = %q, want %q", got, venv)
	}
	if got := resolvePython("/picked/python"); got != "/picked/python" {
		t.Fatalf("explicit python overridden: %q", got)
	}
}
