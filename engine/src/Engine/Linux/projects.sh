# Projects of the login that have a package.json: folder, name and what they use of Playwright. Folders of the system and what programs keep for themselves are left out.
set -- "$HOME"
for folder in /*; do
  case $folder in /bin|/boot|/dev|/etc|/home|/init|/lib*|/lost+found|/media|/mnt|/opt|/proc|/root|/run|/sbin|/snap|/sys|/tmp|/usr|/var) ;; *) if [ -d "$folder" ] && [ ! -L "$folder" ]; then set -- "$@" "$folder"; fi ;; esac
done
if [ -d /var/www ]; then set -- "$@" /var/www; fi
{ timeout 60 find "$@" -xdev -maxdepth 6 \( -name node_modules -o -name '.?*' -o -name dist \) -prune -o -type f -name package.json -readable -print 2>/dev/null || true; } | head -n 300 | while IFS= read -r file; do
  name=$(grep -Eom1 '^[[:space:]]*"name"[[:space:]]*:[[:space:]]*"[^"]*"' "$file" | sed 's/.*:[[:space:]]*"//; s/"$//' | tr '\t' ' ' || true)
  uses=$(grep -Eo '"(@playwright/test|playwright|playwright-core)"[[:space:]]*:' "$file" | tr -d '": \t' | sort -u | tr '\n' ' ' || true)
  printf 'project\t%s\t%s\t%s\n' "${file%/package.json}" "$name" "${uses% }"
done
echo ready
