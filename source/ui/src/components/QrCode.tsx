import qrcode from "qrcode-generator";
import {useMemo} from "react";

// A QR code, drawn here (qrcode-generator, MIT, (c) Kazuhiko Arase), so the address never leaves this computer.
function QrCode(props: {value: string; className?: string}) {
    const {size, path} = useMemo(() => {
        const qr = qrcode(0, "M");
        qr.addData(props.value);
        qr.make();

        const count = qr.getModuleCount();
        let path = "";
        for (let row = 0; row < count; row++) {
            for (let col = 0; col < count; col++) {
                if (qr.isDark(row, col)) path += `M${col} ${row}h1v1h-1z`;
            }
        }
        return {size: count, path};
    }, [props.value]);

    // A quiet zone of 4 modules around the code, as scanners expect
    return (
        <svg
            viewBox={`-4 -4 ${size + 8} ${size + 8}`}
            className={props.className}
            shapeRendering="crispEdges"
            role="img"
            aria-label="QR code"
        >
            <rect x={-4} y={-4} width={size + 8} height={size + 8} fill="white" />
            <path d={path} fill="black" />
        </svg>
    );
}

export default QrCode;
