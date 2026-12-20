// Mnemosyne - backup script.
// Run with:  npm run backup
// Zips the program's source files into the backups folder, named with the
// current version number, e.g. backups/Mnemosyne_v0.1.0.zip.
// Uses tools already built into the computer: tar on Windows 10/11, zip elsewhere.
// Only files Git would upload go in (it asks Git for the list), so anything
// .gitignore keeps private, such as .env files, keys and certificates, never
// ends up in a backup zip. Changes not committed yet are included.
const fs = require('fs');
const os = require('os');
const path = require('path');
const { execFileSync } = require('child_process');

const root = path.resolve(__dirname, '..');
const { version } = require(path.join(root, 'package.json'));
const backupsDir = path.join(root, 'backups');
const zipName = `Mnemosyne_v${version}.zip`;
const zipPath = path.join(backupsDir, zipName);

// What goes into each backup. Bulky or rebuildable things are left out.
const INCLUDE = ['src', 'scripts', 'tests', 'package.json', 'package-lock.json', 'README.md', 'RELEASE_NOTES.md', 'CHANGELOG.md', 'SECURITY.md', 'VERSION', 'LICENSE', 'build', '.github', '.gitignore'].filter((p) =>
  fs.existsSync(path.join(root, p))
);

fs.mkdirSync(backupsDir, { recursive: true });

if (fs.existsSync(zipPath)) {
  console.error(`A backup for version ${version} already exists: backups/${zipName}`);
  console.error('Raise the version number in package.json first, or delete the old zip on purpose.');
  process.exit(1);
}

let listed;
try {
  listed = execFileSync('git', ['ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', ...INCLUDE], { cwd: root, encoding: 'utf8' });
} catch {
  console.error('The backup needs Git, so it can leave out the private files listed in .gitignore.');
  console.error('Install Git from https://git-scm.com (on Windows, Git for Windows: GitHub Desktop alone does not add the "git" command),');
  console.error('then open a new terminal and run "npm run backup" again in a copy of the project cloned with Git or GitHub Desktop.');
  process.exit(1);
}
const files = [...new Set(listed.split('\0').filter((f) => f && fs.existsSync(path.join(root, f))))];
if (!files.length) {
  console.error('Git found no files to back up.');
  process.exit(1);
}

const listFile = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'mnemosyne-backup-')), 'files.txt');
fs.writeFileSync(listFile, files.join('\n') + '\n');
try {
  if (process.platform === 'win32') {
    // Windows' own tar, by its full path: a terminal that came with Git puts a
    // different tar first, and that one can't make zip files.
    const tar = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'tar.exe');
    execFileSync(tar, ['-a', '-c', '-f', zipPath, '-T', listFile], { cwd: root, stdio: 'inherit' });
  } else {
    execFileSync('zip', ['-q', zipPath, '-@'], { cwd: root, input: fs.readFileSync(listFile), stdio: ['pipe', 'inherit', 'inherit'] });
  }
} finally {
  fs.rmSync(path.dirname(listFile), { recursive: true, force: true });
}

const kb = (fs.statSync(zipPath).size / 1024).toFixed(1);
console.log(`Backup saved: backups/${zipName} (${kb} KB, ${files.length} files)`);
