#!/usr/bin/env perl
use strict;
use warnings;

sub localized {
    return ($ENV{MD_CLIP_LANGUAGE} // '') eq 'de' ? $_[0] : $_[1];
}

sub has_visible_text {
    my ($bytes) = @_;
    # utf8::decode ist auch mit Debians perl-base ohne Encode.pm verfügbar.
    my $text = $bytes;
    $text = $bytes unless utf8::decode($text);
    return $text =~ /[^\s\p{White_Space}\p{Default_Ignorable_Code_Point}]/;
}

sub append_result {
    my ($code, $count) = @_;
    my $path = $ENV{MD_CLIP_RESULT_FILE};
    return unless defined $path && length $path;
    my $error = localized("Konvertierungsbericht konnte nicht geschrieben werden.\n", "Could not write the conversion report.\n");
    open(my $file, '>>:raw', $path) or die $error;
    print {$file} "$code\t$count\n" or die $error;
    close($file) or die $error;
}

sub check_rtf_header {
    my ($input) = @_;
    my $head = '';
    my $first = 1;
    while (length($head) < 7) {
        my $count = read($input, my $chunk, 4096);
        die localized("RTF-Kopf konnte nicht gelesen werden.\n", "Could not read the RTF header.\n") unless defined $count;
        last unless $count;
        $head .= $chunk;
        $head =~ s/\A\xEF\xBB\xBF// if $first;
        $first = 0;
        $head =~ s/\A[ \t\r\n\f\x0b]+//;
    }
    return 1 if $head =~ /\A\{\\rtf1(?=[^A-Za-z0-9]|$)/;
    append_result('rtf-header-invalid', 1);
    return 0;
}

unless (caller) {
    binmode(STDIN, ':raw');
    binmode(STDOUT, ':raw');
    my $mode = shift // '';
    if ($mode eq 'visible') {
        my $text = do { local $/; <STDIN> } // '';
        print has_visible_text($text) ? 'yes' : 'no';
    } elsif ($mode eq 'rtf-header' && @ARGV <= 1) {
        my $input = \*STDIN;
        if (@ARGV) {
            open($input, '<:raw', $ARGV[0]) or die localized("RTF-Quelle konnte nicht geöffnet werden.\n", "Could not open the RTF source.\n");
        }
        exit(check_rtf_header($input) ? 0 : 1);
    } elsif ($mode eq 'rtf-newlines' && !@ARGV) {
        # Die RTF-Kurzform für \par vor dem pandoc-Reader ausschreiben.
        local $/ = "\0";
        while (<STDIN>) {
            s/(?<!\\)((?:\\\\)*)\\(\r?\n)/$1\\par$2/g;
            print;
        }
    } else {
        die localized("Konvertierungsprüfung: visible, rtf-header [DATEI] oder rtf-newlines erwartet.\n", "Conversion check: expected visible, rtf-header [FILE] or rtf-newlines.\n");
    }
}

1;
