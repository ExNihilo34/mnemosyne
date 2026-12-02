// Mnemosyne - backup script.
// Run with:  npm run backup
// Zips the program's source files into the backups folder, named with the
// current version number, e.g. backups/Mnemosyne_v0.1.0.zip.
// Uses tools already built into the computer: tar on Windows 10/11, zip elsewhere.
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const root = path.resolve(__dirname, '..');
const { version } = require(path.join(root, 'package.json'));
const backupsDir = path.join(root, 'backups');
const zipName = `Mnemosyne_v${version}.zip`;
const zipPath = path.join(backupsDir, zipName);

// What goes into each backup. Bulky or rebuildable things are left out.
const INCLUDE = ['src', 'scripts', 'tests', 'package.json', 'package-lock.json', 'README.md', 'RELEASE_NOTES.md', 'LICENSE', 'build', '.github', '.gitignore'].filter((p) =>
  fs.existsSync(path.join(root, p))
);

fs.mkdirSync(backupsDir, { recursive: true });

if (fs.existsSync(zipPath)) {
  console.error(`A backup for version ${version} already exists: backups/${zipName}`);
  console.error('Raise the version number in package.json first, or delete the old zip on purpose.');
  process.exit(1);
}

if (process.platform === 'win32') {
  execFileSync('tar.exe', ['-a', '-c', '-f', zipPath, ...INCLUDE], { cwd: root, stdio: 'inherit' });
} else {
  execFileSync('zip', ['-r', '-q', zipPath, ...INCLUDE], { cwd: root, stdio: 'inherit' });
}

const kb = (fs.statSync(zipPath).size / 1024).toFixed(1);
console.log(`Backup saved: backups/${zipName} (${kb} KB)`);
