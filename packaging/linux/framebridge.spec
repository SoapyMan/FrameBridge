# Packs the files that package.sh has laid out; run by it.
Name:           framebridge
Version:        %{version_}
Release:        1
Summary:        The PC's keyboard, mouse and clipboard on the Steam Frame
License:        MIT
URL:            https://github.com/SoapyMan/FrameBridge

Requires:       openssh-clients
Requires:       systemd
Requires:       hicolor-icon-theme
# By library, which is the same in every distribution.
Recommends:     libgtk-3.so.0()(64bit)
Recommends:     libgtk-layer-shell.so.0()(64bit)

# Stripping would cut off FrameBridge's .NET, which is behind the ELF part.
%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none
%global _binary_payload w19.zstdio
# The Frame's package is for another processor.
%global __requires_exclude_from ^/usr/lib/framebridge/frame/.*$
%global __provides_exclude_from ^/usr/lib/framebridge/.*$

%description
FrameBridge types on the Steam Frame with this computer's keyboard, moves the
pointer there with its mouse, and shares the clipboard between the two.

%install
mkdir -p %{buildroot}
cp -a %{root_}/usr %{buildroot}/

%post -f %{scripts_}/after-install.sh
%preun -f %{scripts_}/before-remove.sh
%postun -f %{scripts_}/after-remove.sh

%files
%defattr(-,root,root,-)
/usr/bin/framebridge
/usr/lib/framebridge
/usr/libexec/framebridge-input
/usr/lib/systemd/system/framebridge-input.service
/usr/lib/systemd/system/framebridge-input.socket
/usr/lib/udev/rules.d/70-framebridge-input.rules
/usr/lib/sysusers.d/framebridge.conf
/usr/share/applications/framebridge.desktop
/usr/share/icons/hicolor/256x256/apps/framebridge.png
%doc /usr/share/doc/framebridge
