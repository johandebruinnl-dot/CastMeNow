#!/bin/bash
set -Eeuo pipefail

usage() {
    printf 'Usage: sudo bash %s DEBIAN_LIVE_ISO ISO_SHA512 AGENT_TAR_GZ AGENT_SHA256 CONTROLLER_ORIGIN OUTPUT_ISO\n' "$0"
}

if [[ ${1:-} == --help ]]; then usage; exit 0; fi
if [[ $# != 6 ]]; then usage >&2; exit 2; fi
if [[ $EUID != 0 || $(uname -s) != Linux || $(uname -m) != x86_64 ]]; then
    printf 'Run as root in a Debian 13 x86-64 build environment.\n' >&2
    exit 1
fi

script=$(realpath -e -- "$0")
if [[ ${CASTMENOW_BUILD_MOUNT_NS:-} != 1 ]]; then
    exec unshare --mount --propagation private env CASTMENOW_BUILD_MOUNT_NS=1 bash "$script" "$@"
fi
runtime=$(dirname -- "$script")/runtime
iso=$(realpath -e -- "$1")
archive=$(realpath -e -- "$3")
controller=${5%/}
output_dir=$(realpath -e -- "$(dirname -- "$6")")
output=$output_dir/$(basename -- "$6")

for tool in xorriso unsquashfs mksquashfs mkfs.ext4; do
    command -v "$tool" >/dev/null || { printf 'Missing build tool: %s\n' "$tool" >&2; exit 1; }
done
[[ -f "$iso" && -f "$archive" && -d "$output_dir" && "$output" == *.iso ]]
[[ "$2" =~ ^[[:xdigit:]]{128}$ && "$4" =~ ^[[:xdigit:]]{64}$ ]]
if [[ -e "$output" || -L "$output" ]]; then
    printf 'Output already exists: %s\n' "$output" >&2
    exit 1
fi
if [[ ! "$controller" =~ ^https?://([a-zA-Z0-9.-]+|\[[0-9a-fA-F:]+\])(:[0-9]{1,5})?$ ]]; then
    printf 'Specify a controller origin, for example http://controller.example:5080.\n' >&2
    exit 2
fi

iso_digest=$(sha512sum < "$iso")
agent_digest=$(sha256sum < "$archive")
[[ ${iso_digest%% *} == "${2,,}" ]] || { printf 'Debian ISO checksum mismatch.\n' >&2; exit 1; }
[[ ${agent_digest%% *} == "${4,,}" ]] || { printf 'Agent archive checksum mismatch.\n' >&2; exit 1; }
[[ $(tar -tzf "$archive") == 'CastMeNow.PlayerAgent' ]] || {
    printf 'The agent archive must contain only CastMeNow.PlayerAgent.\n' >&2
    exit 1
}

work=$(mktemp -d "$output_dir/.castmenow-build.XXXXXXXX")
cleanup() {
    local result=$?
    trap - EXIT
    for target in "$work/rootfs/sys" "$work/rootfs/proc" "$work/rootfs/dev"; do
        if mountpoint -q "$target" && ! umount "$target"; then
            printf 'Could not unmount %s. Build workspace preserved at %s.\n' "$target" "$work" >&2
            exit 1
        fi
    done
    rm -rf -- "$work"
    exit "$result"
}
trap cleanup EXIT
cd "$work"

xorriso -osirrox on -indev "$iso" \
    -extract /live/filesystem.squashfs upstream.squashfs \
    -extract /boot/grub/config.cfg grub.cfg \
    -extract /md5sum.txt md5sum.txt
unsquashfs -d rootfs upstream.squashfs
rm -- upstream.squashfs
grep -Fxq 'VERSION_CODENAME=trixie' rootfs/etc/os-release
[[ -x rootfs/usr/bin/xfce4-session ]]

mv -- rootfs/etc/resolv.conf upstream.resolv.conf
cp -L -- /etc/resolv.conf rootfs/etc/resolv.conf
policy=rootfs/usr/sbin/policy-rc.d
if [[ -e "$policy" || -L "$policy" ]]; then mv -- "$policy" upstream.policy-rc.d; fi
printf '#!/bin/sh\nexit 101\n' > "$policy"
chmod 0755 "$policy"
sources=/tmp/cast-me-now-live.list
cat > "rootfs$sources" <<'APT'
deb https://deb.debian.org/debian trixie main
deb https://deb.debian.org/debian trixie-updates main
deb https://security.debian.org/debian-security trixie-security main
APT
apt_sources=(-o "Dir::Etc::SourceList=$sources" -o Dir::Etc::SourceParts=-)
mount --bind /dev rootfs/dev
mount -t proc proc rootfs/proc
mount -t sysfs sysfs rootfs/sys
chroot rootfs env DEBIAN_FRONTEND=noninteractive apt-get "${apt_sources[@]}" update -qq
chroot rootfs env DEBIAN_FRONTEND=noninteractive apt-get "${apt_sources[@]}" install -y --no-install-recommends \
    chromium chromium-sandbox curl fonts-liberation libicu76 libssl3t64 libgssapi-krb5-2
chroot rootfs apt-get clean
find rootfs/var/lib/apt/lists -maxdepth 1 -type f -delete
rm -- "$policy" rootfs/etc/resolv.conf "rootfs$sources"
if [[ -e upstream.policy-rc.d || -L upstream.policy-rc.d ]]; then mv -- upstream.policy-rc.d "$policy"; fi
mv -- upstream.resolv.conf rootfs/etc/resolv.conf

install -d -m 0755 rootfs/opt/castmenow rootfs/etc/{xdg/autostart,skel/Desktop}
tar -xOzf "$archive" -- CastMeNow.PlayerAgent > rootfs/opt/castmenow/CastMeNow.PlayerAgent
chmod 0755 rootfs/opt/castmenow/CastMeNow.PlayerAgent
install -m 0755 "$runtime/chromium-kiosk" rootfs/opt/castmenow/chromium-kiosk
install -m 0644 "$runtime/cast-me-now-autostart.desktop" rootfs/etc/xdg/autostart/cast-me-now-live.desktop
install -m 0755 "$runtime/cast-me-now-live.desktop" rootfs/etc/skel/Desktop/
install -m 0644 "$runtime/"cast-me-now-{live,stop}.desktop rootfs/usr/share/applications/

agent_version=$(chroot rootfs env DOTNET_BUNDLE_EXTRACT_BASE_DIR=/tmp/cast-me-now-build-test \
    /opt/castmenow/CastMeNow.PlayerAgent --version)
[[ "$agent_version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
printf 'Bundled agent: %s\n' "$agent_version"
chroot rootfs /opt/castmenow/chromium-kiosk --version
umount rootfs/sys rootfs/proc rootfs/dev
rm -rf -- rootfs/tmp/cast-me-now-build-test

du -sx --block-size=1 rootfs | cut -f1 > filesystem.size
chroot rootfs dpkg-query -W -f='${Package} ${Version}\n' > filesystem.packages
mksquashfs rootfs filesystem.squashfs -noappend -comp zstd -Xcompression-level 8 -b 1M

install -d -m 0755 overlay/{etc/{castmenow,systemd/system/graphical.target.wants},usr/local/{bin,libexec,sbin},var/lib/castmenow-live}
printf '%s\n' "$controller" > overlay/etc/castmenow/controller
chmod 0644 overlay/etc/castmenow/controller
install -m 0755 "$runtime/cast-me-now-live" overlay/usr/local/bin/
install -m 0755 "$runtime/cast-me-now-settings-mount" overlay/usr/local/sbin/
install -m 0755 "$runtime/cast-me-now-identity" overlay/usr/local/libexec/
install -m 0644 "$runtime/cast-me-now-settings.service" overlay/etc/systemd/system/
ln -s ../cast-me-now-settings.service overlay/etc/systemd/system/graphical.target.wants/cast-me-now-settings.service
mksquashfs overlay filesystem-settings.squashfs -noappend -comp zstd
printf 'filesystem.squashfs\nfilesystem-settings.squashfs\n' > filesystem.module

install -d -m 0755 settings-volume
install -d -m 0700 -o 1000 -g 1000 settings-volume/settings
truncate -s 64M castmenow-data.ext4
mkfs.ext4 -q -F -m 0 -L castmenow-data -E lazy_itable_init=0,lazy_journal_init=0 \
    -d settings-volume castmenow-data.ext4

[[ $(grep -xc 'set default=0' grub.cfg) == 1 ]]
if grep -Eq '^set timeout(_style)?=' grub.cfg; then
    printf 'Expected the original Debian GRUB configuration.\n' >&2
    exit 1
fi
sed -i '/^set default=0$/a set timeout_style=menu\nset timeout=5' grub.cfg

update_digest() {
    local path=$1 file=$2 pattern digest
    pattern=${path//./\\.}
    [[ $(grep -Ec "  \\./$pattern\$" md5sum.txt) == 1 ]]
    digest=$(md5sum < "$file")
    sed -i -E "s#^[[:xdigit:]]{32}(  \\./$pattern)\$#${digest%% *}\\1#" md5sum.txt
    grep -Fxq "${digest%% *}  ./$path" md5sum.txt
}

update_digest boot/grub/config.cfg grub.cfg
update_digest live/filesystem.squashfs filesystem.squashfs
maps=(-map grub.cfg /boot/grub/config.cfg -map filesystem.squashfs /live/filesystem.squashfs)
for metadata in filesystem.size filesystem.packages; do
    if grep -Fq "  ./live/$metadata" md5sum.txt; then
        update_digest "live/$metadata" "$metadata"
        maps+=(-map "$metadata" "/live/$metadata")
    fi
done
for file in filesystem-settings.squashfs filesystem.module; do
    if grep -Fq "  ./live/$file" md5sum.txt; then
        printf 'Unexpected existing live filesystem module: %s\n' "$file" >&2
        exit 1
    fi
    digest=$(md5sum < "$file")
    printf '%s  ./live/%s\n' "${digest%% *}" "$file" >> md5sum.txt
    maps+=(-map "$file" "/live/$file")
done

xorriso -indev "$iso" -outdev image.iso -boot_image any replay \
    -append_partition 3 0x83 castmenow-data.ext4 \
    "${maps[@]}" -map md5sum.txt /md5sum.txt -commit -end
xorriso -indev image.iso -report_el_torito plain -report_system_area plain
ln -T -- image.iso "$output"
sha256sum -- "$output"
