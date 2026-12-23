package main

import (
	"compress/gzip"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strings"
	"time"
)

type Config struct {
	OutputDir string     `json:"output_dir"`
	Databases []Database `json:"databases"`
}
type Database struct {
	Name      string `json:"name"`
	Host      string `json:"host,omitempty"`
	Username  string `json:"username"`
	Password  string `json:"password"`
	ServerURL string `json:"server_url"`
	Token     string `json:"token"`
}
type Prepared struct {
	ID       string `json:"id"`
	Filename string `json:"filename"`
	SHA256   string `json:"sha256"`
	Size     int64  `json:"size"`
}
type PrepareRequest struct {
	Database string `json:"database"`
	Username string `json:"username"`
	Password string `json:"password"`
	Host     string `json:"host,omitempty"`
}

func main() {
	if len(os.Args) > 2 {
		fmt.Fprintln(os.Stderr, "Usage: backup-client.exe [config.json]")
		os.Exit(2)
	}
	configPath := "config.json"
	if len(os.Args) == 2 {
		configPath = os.Args[1]
	}
	if err := run(configPath); err != nil {
		fmt.Fprintln(os.Stderr, "backup failed:", err)
		os.Exit(1)
	}
}

func run(configPath string) error {
	raw, err := os.ReadFile(configPath)
	if err != nil {
		return err
	}
	var cfg Config
	if err = json.Unmarshal(raw, &cfg); err != nil {
		return err
	}
	if len(cfg.Databases) == 0 {
		return errors.New("config has no databases")
	}
	if cfg.OutputDir == "" {
		cfg.OutputDir = "backups"
	}
	if err = os.MkdirAll(cfg.OutputDir, 0700); err != nil {
		return err
	}
	client := &http.Client{Timeout: 30 * time.Minute, CheckRedirect: func(req *http.Request, via []*http.Request) error {
		if len(via) >= 5 {
			return errors.New("too many redirects")
		}
		return nil
	}}
	var failures []string
	for _, db := range cfg.Databases {
		if err := backupOne(client, cfg.OutputDir, db); err != nil {
			failures = append(failures, db.Name+": "+err.Error())
			fmt.Fprintln(os.Stderr, failures[len(failures)-1])
		}
	}
	if len(failures) > 0 {
		return fmt.Errorf("%d database backup(s) failed", len(failures))
	}
	return nil
}

func endpoint(base, action string) (string, error) {
	u, err := url.Parse(base)
	if err != nil {
		return "", err
	}
	if u.Scheme != "https" || u.Host == "" {
		return "", errors.New("server_url must be HTTPS")
	}
	u.Path = strings.TrimRight(u.Path, "/") + "/backup.php"
	u.RawQuery = "action=" + action
	return u.String(), nil
}
func request(client *http.Client, method, target, token string, body io.Reader) (*http.Response, error) {
	req, err := http.NewRequest(method, target, body)
	if err != nil {
		return nil, err
	}
	req.Header.Set("Authorization", "Bearer "+token)
	req.Header.Set("Accept", "application/json")
	if body != nil {
		req.Header.Set("Content-Type", "application/json")
	}
	return client.Do(req)
}

func backupOne(client *http.Client, root string, db Database) error {
	if db.Name == "" || db.Username == "" || db.ServerURL == "" || db.Token == "" {
		return errors.New("name, username, server_url and token are required")
	}
	prepareURL, err := endpoint(db.ServerURL, "prepare")
	if err != nil {
		return err
	}
	body, _ := json.Marshal(PrepareRequest{Database: db.Name, Username: db.Username, Password: db.Password, Host: db.Host})
	resp, err := request(client, http.MethodPost, prepareURL, db.Token, strings.NewReader(string(body)))
	if err != nil {
		return err
	}
	var p Prepared
	err = decodeResponse(resp, &p)
	if err != nil {
		return err
	}
	if !regexp.MustCompile(`^[a-f0-9]{48}$`).MatchString(p.ID) || !regexp.MustCompile(`^[a-f0-9]{64}$`).MatchString(p.SHA256) || p.Size <= 0 {
		return errors.New("server returned invalid metadata")
	}
	downloadURL, err := endpoint(db.ServerURL, "download")
	if err != nil {
		return err
	}
	u, _ := url.Parse(downloadURL)
	q := u.Query()
	q.Set("id", p.ID)
	u.RawQuery = q.Encode()
	resp, err = request(client, http.MethodGet, u.String(), db.Token, nil)
	if err != nil {
		return err
	}
	if resp.StatusCode != http.StatusOK {
		resp.Body.Close()
		return fmt.Errorf("download returned HTTP %d", resp.StatusCode)
	}
	defer resp.Body.Close()
	if !strings.EqualFold(resp.Header.Get("X-Content-SHA256"), p.SHA256) {
		return errors.New("download hash header differs from prepare response")
	}
	if resp.ContentLength >= 0 && resp.ContentLength != p.Size {
		return errors.New("download size differs from prepare response")
	}
	folder := filepath.Join(root, safeName(db.Name))
	if err = os.MkdirAll(folder, 0700); err != nil {
		return err
	}
	filename := filepath.Base(p.Filename)
	if filename == "." || filename == string(filepath.Separator) {
		return errors.New("invalid filename from server")
	}
	tmp, err := os.CreateTemp(folder, ".download-*.tmp")
	if err != nil {
		return err
	}
	tmpName := tmp.Name()
	defer os.Remove(tmpName)
	h := sha256.New()
	n, err := io.Copy(io.MultiWriter(tmp, h), resp.Body)
	if err != nil {
		tmp.Close()
		return err
	}
	if err = tmp.Sync(); err != nil {
		tmp.Close()
		return err
	}
	if err = tmp.Close(); err != nil {
		return err
	}
	gotHash := hex.EncodeToString(h.Sum(nil))
	if n != p.Size || !strings.EqualFold(gotHash, p.SHA256) {
		return errors.New("download failed size or SHA-256 verification")
	}
	if err = verifyGzip(tmpName); err != nil {
		return fmt.Errorf("downloaded gzip is invalid: %w", err)
	}
	dest := filepath.Join(folder, filename)
	if err = os.Rename(tmpName, dest); err != nil {
		return err
	}
	if err = retainThree(folder); err != nil {
		return err
	}
	deleteURL, err := endpoint(db.ServerURL, "delete")
	if err != nil {
		return err
	}
	delBody, _ := json.Marshal(map[string]string{"id": p.ID, "sha256": p.SHA256})
	resp, err = request(client, http.MethodPost, deleteURL, db.Token, strings.NewReader(string(delBody)))
	if err != nil {
		return fmt.Errorf("backup saved locally, server cleanup request failed: %w", err)
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return fmt.Errorf("backup saved locally, server cleanup returned HTTP %d", resp.StatusCode)
	}
	fmt.Printf("Saved %s (%d bytes, SHA-256 verified)\n", dest, n)
	return nil
}

func decodeResponse(resp *http.Response, out any) error {
	defer resp.Body.Close()
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		b, _ := io.ReadAll(io.LimitReader(resp.Body, 2048))
		return fmt.Errorf("server returned HTTP %d: %s", resp.StatusCode, strings.TrimSpace(string(b)))
	}
	return json.NewDecoder(io.LimitReader(resp.Body, 1<<20)).Decode(out)
}
func verifyGzip(path string) error {
	f, err := os.Open(path)
	if err != nil {
		return err
	}
	defer f.Close()
	gz, err := gzip.NewReader(f)
	if err != nil {
		return err
	}
	defer gz.Close()
	_, err = io.Copy(io.Discard, gz)
	return err
}
func safeName(s string) string {
	s = regexp.MustCompile(`[^A-Za-z0-9_.-]+`).ReplaceAllString(s, "_")
	s = strings.Trim(s, "._")
	if s == "" {
		return "database"
	}
	return s
}
func retainThree(dir string) error {
	entries, err := os.ReadDir(dir)
	if err != nil {
		return err
	}
	type item struct {
		name string
		mod  time.Time
	}
	var files []item
	for _, e := range entries {
		if !e.IsDir() && strings.HasSuffix(e.Name(), ".sql.gz") {
			info, er := e.Info()
			if er != nil {
				return er
			}
			files = append(files, item{e.Name(), info.ModTime()})
		}
	}
	sort.Slice(files, func(i, j int) bool {
		if files[i].mod.Equal(files[j].mod) {
			return files[i].name > files[j].name
		}
		return files[i].mod.After(files[j].mod)
	})
	if len(files) > 3 {
		for _, f := range files[3:] {
			if err := os.Remove(filepath.Join(dir, f.name)); err != nil {
				return err
			}
		}
	}
	return nil
}
