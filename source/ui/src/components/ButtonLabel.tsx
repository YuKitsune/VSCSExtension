function ButtonLabel({label}: {label: string[]}) {
    return label.map((s, index) => (
        <p key={index} className="max-w-full truncate">
            {s}
        </p>
    ));
}

export default ButtonLabel;
