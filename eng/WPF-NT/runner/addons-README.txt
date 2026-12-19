Add-ons of the WPF NT runner: one folder per add-on, each with a wpf-nt-addon.json.

wpf-nt adds the assemblies of every add-on here to the framework an application runs on. Windows Forms is such an
add-on (the folder "winforms"); it is not part of the wpf-nt archive. See "Windows Forms add-on" in
https://github.com/iceteagroup/WPF-NT/blob/main/docs/RUNNER.md

"wpf-nt --info" lists the add-ons in effect. Add-ons are also looked for in ~/.local/share/wpf-nt/addons
($XDG_DATA_HOME/wpf-nt/addons) and in the folders named by --addon or WPFNT_ADDONS.
