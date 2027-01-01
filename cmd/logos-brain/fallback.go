package main

import (
	"encoding/json"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"time"
)

// dependency args resolve {ini:logos.*} at host spawn,
// but ini seeding (model_dir/python migrated from the
// retired shell) happens on module activate -- after
// the first spawn. so an empty -model-dir must not mean
// asr unavailable when the machine already knows where
// the model is: fall back to the legacy shell
// settings.json, then the eval layout under Documents.
// explicit flags always win; fallback only fills gaps.
// genericPython is the settings default, not a choice:
// "python"/"python3"/"" mean nobody picked an interpreter,
// so they must never clobber the venv the brain resolved
// at boot (oz jan 1: phoneme/streaming "model not loaded"
// toasts on every shell swap -- control sync sent the
// default, idempotent-load compared it against the boot
// venv, missed, and reloaded workers under a bare python
// with no sherpa_onnx).
func genericPython(python string) bool {
	switch strings.ToLower(strings.TrimSpace(python)) {
	case "", "python", "python3", "python.exe", "python3.exe":
		return true
	}
	return false
}

// resolvePython fills a generic interpreter from the same
// places boot does: legacy settings, then the eval venv.
func resolvePython(python string) string {
	if !genericPython(python) {
		return python
	}
	if legacy := readLegacySettings(); !genericPython(legacy.Python) {
		return legacy.Python
	}
	if _, py := evalLayout(); py != "" {
		return py
	}
	if py := evalVenvPython(); py != "" {
		return py
	}
	return "python"
}

func resolveModelPython(modelDir, python string) (string, string, string) {
	if modelDir != "" && !genericPython(python) {
		return modelDir, python, ""
	}
	legacy := readLegacySettings()
	source := ""
	if modelDir == "" && legacy.ModelDir != "" {
		modelDir = legacy.ModelDir
		source = "legacy settings.json"
	}
	if genericPython(python) && !genericPython(legacy.Python) {
		python = legacy.Python
		if source == "" {
			source = "legacy settings.json"
		}
	}
	if modelDir == "" {
		if dir, py := evalLayout(); dir != "" {
			modelDir = dir
			source = "eval layout"
			if genericPython(python) && py != "" {
				python = py
			}
		}
	}
	if genericPython(python) {
		if py := evalVenvPython(); py != "" {
			python = py
			if source == "" {
				source = "eval layout"
			}
		}
	}
	if python == "" {
		python = "python"
	}
	return modelDir, python, source
}

// discoverAuxModelDir finds a phoneme/streaming model the
// machine already has, so an empty ini dir just loads
// (oz jan 1) instead of toasting unavailable. searched:
// ~/Documents/la-logos-models/<name> (where the dec 26
// downloads landed) and the eval models dir. a candidate
// must carry its required files, never just a name match.
func discoverAuxModelDir(model string) string {
	home, err := os.UserHomeDir()
	if err != nil {
		return ""
	}
	var patterns, required []string
	switch model {
	case "zipa":
		patterns = []string{"*zipa*"}
		required = []string{"model.int8.onnx", "tokens.txt"}
	case "zipformer-streaming":
		patterns = []string{"*streaming*zipformer*", "*zipformer*streaming*"}
		required = []string{
			"encoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx",
			"decoder-epoch-99-avg-1-chunk-16-left-128.int8.onnx",
			"joiner-epoch-99-avg-1-chunk-16-left-128.int8.onnx",
			"tokens.txt",
		}
	default:
		return ""
	}
	for _, base := range []string{
		filepath.Join(home, "Documents", "la-logos-models"),
		filepath.Join(home, "Documents", "la-logos-eval", "models"),
	} {
		for _, pattern := range patterns {
			matches, _ := filepath.Glob(filepath.Join(base, pattern))
			for _, m := range matches {
				ok := true
				for _, f := range required {
					if st, err := os.Stat(filepath.Join(m, f)); err != nil || st.IsDir() {
						ok = false
						break
					}
				}
				if ok {
					return m
				}
			}
		}
	}
	return ""
}

// resolveAuxModelDirs fills empty phoneme/streaming dirs
// by discovery; explicit dirs always win.
func resolveAuxModelDirs(phonemeDir, streamingDir string) (string, string) {
	if phonemeDir == "" {
		phonemeDir = discoverAuxModelDir("zipa")
	}
	if streamingDir == "" {
		streamingDir = discoverAuxModelDir("zipformer-streaming")
	}
	return phonemeDir, streamingDir
}

type legacySettings struct {
	ModelDir string `json:"ModelDir"`
	Python   string `json:"Python"`
}

func readLegacySettings() legacySettings {
	cfg, err := os.UserConfigDir()
	if err != nil {
		return legacySettings{}
	}
	data, err := os.ReadFile(filepath.Join(cfg, "la-logos", "settings.json"))
	if err != nil {
		return legacySettings{}
	}
	var s legacySettings
	if json.Unmarshal(data, &s) != nil {
		return legacySettings{}
	}
	return s
}

// ~/Documents/la-logos-eval/{models/<parakeet>,.venv} --
// the bench layout the model was first proven in.
func evalLayout() (string, string) {
	home, err := os.UserHomeDir()
	if err != nil {
		return "", ""
	}
	base := filepath.Join(home, "Documents", "la-logos-eval")
	models, _ := filepath.Glob(filepath.Join(base, "models", "*parakeet*"))
	modelDir := ""
	for _, m := range models {
		if st, err := os.Stat(filepath.Join(m, "encoder.int8.onnx")); err == nil && !st.IsDir() {
			modelDir = m
			break
		}
	}
	if modelDir == "" {
		return "", ""
	}
	return modelDir, evalVenvPython()
}

func evalVenvPython() string {
	home, err := os.UserHomeDir()
	if err != nil {
		return ""
	}
	base := filepath.Join(home, "Documents", "la-logos-eval")
	for _, p := range []string{
		filepath.Join(base, ".venv", "Scripts", "python.exe"),
		filepath.Join(base, ".venv", "bin", "python"),
	} {
		if _, err := os.Stat(p); err == nil {
			return p
		}
	}
	return ""
}

// port already bound: is the holder a healthy la.logos
// brain (the standalone-era leftover) or something else?
// healthy holder -> exit 0 with a clear log instead of
// crash-looping against the host restart cap; the
// health url answers through the holder either way.
func probeExistingBrain(addr string) (healthy bool, detail string) {
	client := &http.Client{Timeout: 2 * time.Second}
	resp, err := client.Get("http://" + addr + "/status")
	if err != nil {
		return false, err.Error()
	}
	defer resp.Body.Close()
	body, _ := io.ReadAll(io.LimitReader(resp.Body, 4096))
	var status struct {
		AsrReady *bool  `json:"asr_ready"`
		Asr      string `json:"asr"`
	}
	if resp.StatusCode != http.StatusOK ||
		json.Unmarshal(body, &status) != nil ||
		status.AsrReady == nil {
		return false, "holder is not a la.logos brain: " +
			strings.TrimSpace(string(body))
	}
	return true, "existing brain asr_ready=" +
		map[bool]string{true: "true", false: "false"}[*status.AsrReady] +
		" (" + status.Asr + ")"
}
